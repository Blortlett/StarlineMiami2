"""Creates/updates the build-mode piece prefabs (Smeltery, Crafting Station) through the editor.
Grey-box machines: a body box, a glowing core and a light. Usage (editor open): python Tools/setup_placeables.py"""
import json, subprocess, uuid
C=r"C:\Program Files (x86)\Steam\steamapps\common\sbox\bin\managed\sbox-cli.exe"; ROOT=r"C:\Users\John\source\repos\SpaceBox\spacebox"
def cli(t,a,ok=False):
    r=subprocess.run([C,"--call",t,json.dumps(a)],cwd=ROOT,capture_output=True,text=True,encoding="utf-8")
    if r.returncode and not ok: raise SystemExit(r.stderr or r.stdout)
    return r.returncode==0
def g(n): return str(uuid.uuid5(uuid.NAMESPACE_URL,"spacebox/placeable/"+n))
def go(name,key,comps,children=(),pos="0,0,0",scale="1,1,1"):
    return {"__guid":g(key),"__version":1,"Flags":0,"Name":name,"Position":pos,"Rotation":"0,0,0,1","Scale":scale,"Tags":"","Enabled":True,"Components":comps,"Children":list(children)}
def piece(key,name,station,fx,fy,color,glow):
    h=80
    body=go("Body",key+"/body",[{"__type":"Sandbox.ModelRenderer","__guid":g(key+"/body/r"),"__enabled":True,"Model":"models/dev/box.vmdl","Tint":color,"RenderType":"On","BodyGroups":18446744073709551615}],
            pos=f"0,0,{h/2}",scale=f"{fx/50},{fy/50},{h/50}")
    core=go("Core",key+"/core",[{"__type":"Sandbox.ModelRenderer","__guid":g(key+"/core/r"),"__enabled":True,"Model":"models/dev/sphere.vmdl","MaterialOverride":"materials/scifi_space/glow.vmat","Tint":glow,"RenderType":"Off","BodyGroups":18446744073709551615},
            {"__type":"Sandbox.PointLight","__guid":g(key+"/core/l"),"__enabled":True,"LightColor":glow,"Radius":220,"Shadows":False}],pos=f"0,0,{h+8}",scale="0.45,0.45,0.25")
    root=go(name,key,[
        {"__type":"SpaceBox.CraftingBench","__guid":g(key+"/bench"),"__enabled":True,"Station":station,"Prompt":name,"Range":110},
        {"__type":"SpaceBox.InteriorBox","__guid":g(key+"/box"),"__enabled":True,"Kind":"Wall","Size":f"{fx},{fy},{h}","DrawGreybox":False},
        {"__type":"SpaceBox.PlacedPiece","__guid":g(key+"/piece"),"__enabled":True,"Footprint":f"{fx},{fy}"},
    ],[body,core])
    doc={"RootObject":root,"ResourceVersion":2,"ShowInMenu":False,"MenuPath":None,"MenuIcon":None,"DontBreakAsTemplate":False,"__references":[],"__version":2}
    path=f"prefabs/placeables/{key}.prefab"
    if not cli("create_asset",{"type":"prefab","path":path,"json":json.dumps(doc)},ok=True):
        cli("asset_write",{"path":path,"json":json.dumps(doc)})
    print(path)
piece("smeltery","Smeltery","Smeltery",50,50,"0.55,0.42,0.36,1","2.2,0.9,0.3,1")
piece("crafting_station","Crafting Station","CraftingStation",60,44,"0.36,0.45,0.55,1","0.4,1.2,2.2,1")
