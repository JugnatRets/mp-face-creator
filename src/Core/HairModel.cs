using System.Buffers.Binary;
using System.Text.Json;
using CodeWalker.GameFiles;
using CodeWalker.Utils;

namespace MpFaceCreator;

/// <summary>
/// Turns a hair drawable into one block of bytes for the page: a uint32 header length, a JSON header, then the data it points to.
/// Each part has positions and normals (float3), texture coordinates (float2) and uint16 indices. Textures are whole .dds files.
/// </summary>
static class HairModel
{
    public static byte[] Pack(YddFile ydd, YtdFile? ytd, int maxTexture)
    {
        var data = new MemoryStream(); var textures = new List<object>(); var known = new Dictionary<Texture, int>();
        long Put(ReadOnlySpan<byte> bytes) { while (data.Length % 4 != 0) data.WriteByte(0); long at = data.Length; data.Write(bytes); return at; }
        int Add(Texture? t, int max)
        {
            if (t == null) return -1;
            if (known.TryGetValue(t, out int i)) return i;
            var dds = HeadPacks.ToDds(t, max);
            textures.Add(new { offset = Put(dds), length = dds.Length, mask = IsMask(t) }); return known[t] = textures.Count - 1;
        }

        var drawable = ydd.Drawables.First(); var inside = drawable.ShaderGroup?.TextureDictionary?.Textures?.data_items ?? [];
        var outside = ytd?.TextureDict?.Textures?.data_items ?? [];
        Texture? Own(ShaderFX? s, ShaderParamNames p) => Value(s, p) is TextureBase { Name: { } n } ? inside.FirstOrDefault(t => t.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) : null;
        // The game puts the style's own texture file on the mesh whatever the material calls it, so the names often don't match.
        Texture? Diffuse(ShaderFX? s)
        {
            var name = (Value(s, ShaderParamNames.DiffuseSampler) as TextureBase)?.Name;
            return Own(s, ShaderParamNames.DiffuseSampler) ?? outside.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? outside.FirstOrDefault();
        }

        var parts = new List<object>(); bool damaged = false;
        foreach (var geometry in drawable.DrawableModels.High.SelectMany(m => m.Geometries))
        {
            var vd = geometry.VertexData; int n = Math.Min(vd.VertexCount, 65536); var indices = geometry.IndexBuffer.Indices; var s = geometry.Shader; var flags = vd.Info.Flags;   // 16-bit indices reach no further
            if (n == 0 || indices.Length == 0) continue;
            // Most of Rockstar's styles end with a coarse cap around all the hair. Its layout has nothing to do with the texture, so it can't be meant to be seen.
            if (Number(s, ShaderParamNames.orderNumber, 0) == 1) continue;
            var points = new float[n * 8]; bool normals = (flags & (1u << (int)VertexSemantics.Normal)) != 0, uvs = (flags & (1u << (int)VertexSemantics.TexCoord0)) != 0;
            for (int v = 0; v < n; v++)
            {
                var p = vd.GetVector3(v, (int)VertexSemantics.Position); (points[v * 3], points[v * 3 + 1], points[v * 3 + 2]) = (p.X, p.Y, p.Z);
                if (normals) { var q = vd.GetVector3(v, (int)VertexSemantics.Normal); int at = (n + v) * 3; (points[at], points[at + 1], points[at + 2]) = (q.X, q.Y, q.Z); }
                if (uvs) { var t = vd.GetVector2(v, (int)VertexSemantics.TexCoord0); int at = n * 6 + v * 2; (points[at], points[at + 1]) = (t.X, t.Y); }
            }
            // Some files hold garbage instead of a mesh. No hair reaches 3 metres.
            if (Enumerable.Range(0, n).Count(v => !(Math.Abs(points[v * 3]) + Math.Abs(points[v * 3 + 1]) + Math.Abs(points[v * 3 + 2]) < 3)) > n / 50) { damaged = true; continue; }
            // A few broken numbers in a mesh shouldn't cost the whole style: those corners fold onto a sound one.
            int sound = Enumerable.Range(0, n).FirstOrDefault(v => float.IsFinite(points[v * 3] + points[v * 3 + 1] + points[v * 3 + 2]), -1);
            if (sound < 0) continue;
            for (int i = 0; i < points.Length; i++) if (!float.IsFinite(points[i])) points[i] = i < n * 3 ? points[sound * 3 + i % 3] : 0;
            var bytes = new byte[points.Length * 4]; Buffer.BlockCopy(points, 0, bytes, 0, bytes.Length);
            var order = new byte[indices.Length * 2]; Buffer.BlockCopy(indices, 0, order, 0, order.Length);
            var bump = Own(s, ShaderParamNames.BumpSampler); if (bump is { Width: <= 4 }) bump = null;   // Rockstar's stand-in for "flat"
            parts.Add(new
            {
                kind = s.RenderBucket switch { 0 => "solid", 1 or 2 => "blend", _ => "cut" },
                vertices = n, indices = indices.Length, points = Put(bytes), order = Put(order), diffuse = Add(Diffuse(s), maxTexture), bump = Add(bump, Math.Min(maxTexture, 1024)),
                bias = Number(s, ShaderParamNames.AnisotropicAlphaBias, 1), bumpiness = Number(s, ShaderParamNames.bumpiness, 1),
            });
        }
        if (parts.Count == 0 && damaged) throw new InvalidDataException("Damaged mesh.");
        var header = JsonSerializer.SerializeToUtf8Bytes(new { parts, textures }, Json.Options);
        int start = (4 + header.Length + 3) / 4 * 4; var all = new byte[start + data.Length];
        BinaryPrimitives.WriteInt32LittleEndian(all, header.Length); header.CopyTo(all, 4); data.ToArray().CopyTo(all, start);
        return all;
    }

    static object? Value(ShaderFX? s, ShaderParamNames name)
    {
        var list = s?.ParametersList; int i = list?.Hashes == null ? -1 : Array.IndexOf(list.Hashes, (MetaName)(uint)name);
        return i < 0 ? null : list!.Parameters[i].Data;
    }
    static float Number(ShaderFX? s, ShaderParamNames name, float otherwise) => Value(s, name) is SharpDX.Vector4 v ? v.X : otherwise;

    /// <summary>
    /// Colourable hair is stored as green for light and shade and red for streaks, without blue. Nothing in the files says which kind a texture is, so its colours decide:
    /// real hair is never greener than it is red. Modders' versions aren't always clean, and hats can fill most of a texture, so a small share of such pixels is enough.
    /// </summary>
    static bool IsMask(Texture t)
    {
        var (seen, odd, reds, greens, blues) = Colours(t);
        if (blues > Math.Max(reds, greens) * 0.9) return false;   // grey, black, blue or teal
        return odd > seen * 0.012 || greens > Math.Max(reds, blues) * 1.15 || greens > reds * 1.08 && blues < greens * 0.5;
    }

    /// <summary>A texture that is a mask nearly everywhere. Makeup can be painted green, so for makeup a few such pixels prove nothing.</summary>
    internal static bool IsPureMask(Texture t) => Colours(t) is var c && c.Odd > c.Seen * 0.9;

    /// <summary>Counts the visible pixels and those only a mask would have, and adds up the colours. Works on a small copy when the texture has one.</summary>
    static (int Seen, int Odd, double Reds, double Greens, double Blues) Colours(Texture t)
    {
        int level = 0; if (t.Format is not (TextureFormat.D3DFMT_DXT1 or TextureFormat.D3DFMT_DXT5) || HeadPacks.HasLevels(t)) while (level + 1 < t.Levels && Math.Max(t.Width, t.Height) >> level > 128) level++;
        byte[]? px = null;
        // Some textures promise more levels than they have.
        for (; px == null; level--) try { px = DDSIO.GetPixels(t, level); } catch (Exception) { if (level == 0) return default; }
        int seen = 0, odd = 0; double reds = 0, greens = 0, blues = 0;
        for (int i = 0; i + 3 < px.Length; i += 4)
        {
            int blue = px[i], green = px[i + 1], red = px[i + 2];
            if (px[i + 3] < 77 || red + green + blue <= 24 || blue > 120 && red + green < blue / 2) continue;   // see-through, black, or the pure blue of hair ties, scarves and feathers
            seen++; reds += red; greens += green; blues += blue; if (green > red * 1.25 && blue < green * 0.35) odd++;
        }
        return (seen, odd, reds, greens, blues);
    }
}
