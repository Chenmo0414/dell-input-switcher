"""Inspect the extracted resource catalog, independently of the ICNS fallback."""
import json
from pathlib import Path
import subprocess
import sys


def check(resources):
    catalog = resources / "Assets.car"
    rows = json.loads(subprocess.check_output(["xcrun", "assetutil", "-I", str(catalog)]))
    stacks = [r for r in rows if r.get("Name") == "AppIcon" and r.get("AssetType") == "IconImageStack"]
    if not {"NSAppearanceNameAqua", "NSAppearanceNameDarkAqua"} <= {s.get("Appearance") for s in stacks}:
        raise ValueError("Missing light or dark AppIcon stack")
    for stack in stacks:
        groups = {l["Name"] for l in stack.get("Layers", []) if l.get("AssetType") == "IconGroup"
                  and l.get("LayerHasSpecular") and l.get("LayerTranslucency", 0) > 0}
        if not {"AppIcon/Switch", "AppIcon/Keyboard and mouse"} <= groups:
            raise ValueError("Missing Liquid Glass group in AppIcon")
    vectors = {layer["Name"] for row in rows if row.get("AssetType") == "IconGroup"
               for layer in row.get("Layers", []) if layer.get("LayerHasLightingEffects")}
    for image in ("ToWindows", "ToMac", "Peripherals"):
        if "AppIcon_Assets/" + image not in vectors:
            raise ValueError(f"Missing lit artwork: {image}")
    for name in ("MenuTemplate.png", "MenuTemplate@2x.png"):
        if (resources / name).read_bytes() != (Path(__file__).resolve().parents[1] / "mac/Resources" / name).read_bytes():
            raise ValueError(f"Menu asset mismatch: {name}")
    print(f"PASS: {len(stacks)} AppIcon appearances, two glass groups, three lit vector layers and both menu images")


if __name__ == "__main__":
    check(Path(sys.argv[1]))
