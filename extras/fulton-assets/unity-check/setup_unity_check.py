"""Fill a disposable Unity project with the Fulton editor check.

Usage (any Python 3, no packages needed):

    python setup_unity_check.py <unity-project> <work>

<unity-project> is a NEW, empty project made with Unity Hub (3D, Built-in render
pipeline). Never point this at the asset-bundle project. <work> is the folder
build_fulton_assets.py wrote (it needs <work>/fbx).

It copies the check scripts, the FBX exports with their textures and the shipped
runtime payload, copies the plugin's FultonPropLibrary.cs (only its namespace
syntax changes, because the editor compiles C# 9), and adds Unity's Newtonsoft
JSON package to Packages/manifest.json. Open the project, then run
TSC > Run Fulton Unity check (it also runs once after the first import).
"""
import json
import shutil
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
LIBRARY = REPO / "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPropLibrary.cs"
PAYLOAD = REPO / "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton"
NAMESPACE = "namespace SamSWAT.FireSupport.ArysReloaded.Unity;\n"
NEWTONSOFT = ("com.unity.nuget.newtonsoft-json", "3.2.1")


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    project, work = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
    manifest_path = project / "Packages" / "manifest.json"
    if not (project / "Assets").is_dir() or not manifest_path.is_file():
        sys.exit(f"{project} is not a Unity project (no Assets/ or Packages/manifest.json).")
    fbx = work / "fbx"
    if not any(fbx.glob("Fulton_*.fbx")):
        sys.exit(f"No Fulton_*.fbx in {fbx}; run build_fulton_assets.py first.")

    assets = project / "Assets"
    copy_tree(HERE / "Editor", assets / "Editor")
    copy_tree(HERE / "Runtime", assets / "FultonRuntime")

    source = LIBRARY.read_text(encoding="utf-8").replace("\r\n", "\n")
    head, found, body = source.partition(NAMESPACE)
    if not found:
        sys.exit(f"{LIBRARY} no longer uses a file-scoped namespace; update this script.")
    converted = ("// Copied unchanged from project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPropLibrary.cs\n"
                 "// except for the block namespace (Unity compiles C# 9). Used only by the Fulton Unity check.\n"
                 + head + NAMESPACE.rstrip(";\n") + "\n{\n" + body.rstrip("\n") + "\n}\n")
    (assets / "FultonRuntime" / "FultonPropLibrary.cs").write_text(converted, encoding="utf-8")

    target = assets / "FultonFbx"
    (target / "Textures").mkdir(parents=True, exist_ok=True)
    for model in sorted(fbx.glob("Fulton_*.fbx")):
        shutil.copy2(model, target / model.name)
    for texture in sorted(list(fbx.glob("*.fbm/*.png")) + list(fbx.glob("*.fbm/*.jpg"))):
        shutil.copy2(texture, target / "Textures" / texture.name)

    payload = project / "FultonPayload" / "assets" / "content" / "fulton"
    payload.mkdir(parents=True, exist_ok=True)
    for item in sorted(PAYLOAD.iterdir()):
        if item.suffix in (".json", ".png", ".jpg"):
            shutil.copy2(item, payload / item.name)

    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    dependencies = manifest.setdefault("dependencies", {})
    if NEWTONSOFT[0] not in dependencies:
        dependencies[NEWTONSOFT[0]] = NEWTONSOFT[1]
        manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")

    print(f"Fulton Unity check ready in {project}. Open it and run TSC > Run Fulton Unity check;"
          f" results go to {project / 'Evidence'}.")


def copy_tree(source, target):
    target.mkdir(parents=True, exist_ok=True)
    for item in sorted(source.glob("*.cs")):
        shutil.copy2(item, target / item.name)


if __name__ == "__main__":
    main()
