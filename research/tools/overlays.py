import xml.etree.ElementTree as ET, json
r=ET.parse('data/raw/meta_update/facial_overlays.meta').getroot()
o={}
for c in r:
    o[c.tag]=[(i.text or '').strip() for i in c]; print(c.tag,dict(c.attrib),len(o[c.tag]),o[c.tag][:1],'..',o[c.tag][-1:])
json.dump(o,open('data/facial_overlays.json','w'),indent=1)
