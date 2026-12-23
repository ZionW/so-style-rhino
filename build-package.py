"""Build a Rhino 9 Yak package using the locally installed Rhino SDK and Yak CLI."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parent
MAC_RHINO = Path("/Applications/Rhino 9.app")
WIN_RHINO = Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "Rhino 9"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--platform", choices=("mac", "win", "any"), default="mac")
    parser.add_argument("--rhino-system", type=Path, help="Folder containing RhinoCommon.dll")
    parser.add_argument("--yak", type=Path, help="Yak CLI executable")
    args = parser.parse_args()

    yak = args.yak or (
        WIN_RHINO / "System" / "Yak.exe" if os.name == "nt"
        else MAC_RHINO / "Contents" / "Resources" / "bin" / "yak"
    )
    build = ["dotnet", "build", str(ROOT / "src" / "SOStyleRhino.csproj"), "-c", "Release"]
    if args.rhino_system:
        build.append("-p:RhinoSystem=" + str(args.rhino_system))
    subprocess.run(build, check=True)

    with tempfile.TemporaryDirectory(prefix="so-style-yak-") as staging:
        target = Path(staging)
        files = {
            "so-style-rhino.rhp": ROOT / "src/bin/Release/net10.0/so-style-rhino.dll",
            "so-style-rhino.rui": ROOT / "assets/SOStyleRhino.rui",
            "SO-STYLE-Sample.3dm": ROOT / "assets/SO-STYLE-Sample.3dm",
            "PanelControls.py": ROOT / "src/PanelControls.py",
            "manifest.yml": ROOT / "manifest.yml",
        }
        for name, source in files.items():
            shutil.copyfile(source, target / name)
        subprocess.run([str(yak), "build", "--platform", args.platform], cwd=target, check=True)
        package, = target.glob("*.yak")
        dist = ROOT / "dist"
        dist.mkdir(exist_ok=True)
        shutil.copyfile(package, dist / package.name)
        print(dist / package.name)


if __name__ == "__main__":
    main()
