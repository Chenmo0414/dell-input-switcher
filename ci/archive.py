"""Create both previews from explicit files, then test the extracted client."""
import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
DOCS = (
    "LICENSE", "THIRD_PARTY.md", "README.md", "README.zh-CN.md", "assets/AppIcon.png", "assets/Windows.png",
    "docs/acceptance.md", "docs/maintenance.md", "docs/research.md",
    "shared-config/profiles.xml", "shared-config/README.md",
)
CONTENTS = (
    "Info.plist", "MacOS/DisplaySwitch", "Helpers/m1ddc", "_CodeSignature/CodeResources",
    "Resources/AppIcon.icns", "Resources/LICENSE", "Resources/THIRD_PARTY.md",
    "Resources/Assets.car", "Resources/MenuTemplate.png", "Resources/MenuTemplate@2x.png",
    "Resources/m1ddc-LICENSE.txt", "Resources/profiles.xml",
)


def files_for(platform, output):
    if platform == "windows":
        binary = "Input-Tandem/DellInputSwitcher.exe"
        files = {"Input-Tandem/" + name: ROOT / name for name in DOCS}
        files[binary] = output / "DellInputSwitcher.exe"
        return "Windows", binary, files
    if platform == "mac":
        prefix = "Input Tandem.app/Contents/"
        files = {prefix + name: output / prefix / name for name in CONTENTS}
        for name in ("LICENSE", "THIRD_PARTY.md", "shared-config/profiles.xml"):
            if files[prefix + "Resources/" + Path(name).name].read_bytes() != (ROOT / name).read_bytes():
                raise ValueError(f"Rebuild the app before packaging changed {name}")
        return "macOS-arm64", prefix + "MacOS/DisplaySwitch", files
    raise ValueError("Expected windows or mac")


def package(platform):
    output = ROOT / platform / "dist"
    label, binary, files = files_for(platform, output)
    name = f"Input-Tandem-{label}-preview.zip"
    with tempfile.TemporaryDirectory(dir=output) as work:
        archive = Path(work, name)
        with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED) as writer:
            for member, source in files.items():
                if source.is_symlink() or not source.is_file() or not source.stat().st_size:
                    raise ValueError(f"Invalid package input: {member}")
                writer.write(source, member)
        with zipfile.ZipFile(archive) as reader:
            if sorted(reader.namelist()) != sorted(files) or reader.testzip() is not None:
                raise ValueError("Preview archive failed verification")
            if platform == "windows":
                reader.extractall(work)
        if platform == "mac":
            # Check the stored executable modes with the system's ZIP extractor.
            subprocess.run(["ditto", "-x", "-k", str(archive), work], check=True, timeout=30)
            subprocess.run(["codesign", "--verify", "--strict", "--deep",
                            str(Path(work, "Input Tandem.app"))], check=True, timeout=30)
            subprocess.run([sys.executable, str(ROOT / "ci/check_icon.py"),
                            str(Path(work, "Input Tandem.app/Contents/Resources"))], check=True, timeout=30)
        exe = Path(work, binary)
        subprocess.run([str(exe), "--self-test"], check=True, timeout=30, cwd=work)
        subprocess.run([sys.executable, str(ROOT / "ci/config_contract.py"), str(exe)],
                       check=True, timeout=120, cwd=work)
        digest = hashlib.sha256(archive.read_bytes()).hexdigest()
        line = f"{digest}  {name}\n".encode("ascii")
        archive.replace(output / name)
        (output / "SHA256SUMS").write_bytes(line)
        print(f"Verified {len(files)} archive files and packaged self-test")
        print(line.decode("ascii"), end="")


if __name__ == "__main__":
    package(sys.argv[1])
