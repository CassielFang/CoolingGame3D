import json
base=r"D:\Project\ProfessionalGameProject\MiChengShuangTan3D\Assets\Resources\Cases\Chapter1"
d=json.load(open(base+r"\dialogues.json",encoding="utf-8-sig"))
for x in d:
    if x["Id"] in ("VN01","VN02","VN26"):
        print("==",x["Id"],x["Title"],len(x["Lines"]))
        for i,l in enumerate(x["Lines"]):
            print(i,l["Kind"],l["Speaker"],"|",l["Text"][:80],"| img=",l["ImageArtKey"],"L=",l["LeftArtKey"],"R=",l["RightArtKey"])
