import argparse
import shutil
import sys
from importlib.metadata import distribution
from pathlib import Path


def copy_wheel_license(package, relative_path, destination):
    wheel = distribution(package)
    match = next(
        entry
        for entry in wheel.files
        if entry.as_posix().endswith(relative_path)
        and ".dist-info/" in entry.as_posix()
    )
    shutil.copyfile(wheel.locate_file(match), destination)


def main():
    parser = argparse.ArgumentParser(description="Collect licenses for the Boti installer.")
    parser.add_argument("destination", type=Path)
    parser.add_argument("dotnet_root", type=Path)
    args = parser.parse_args()
    args.destination.mkdir(parents=True, exist_ok=True)

    shutil.copyfile(Path(sys.base_prefix) / "LICENSE.txt", args.destination / "Python.txt")
    shutil.copyfile(args.dotnet_root / "LICENSE.txt", args.destination / "DotNet.txt")
    shutil.copyfile(args.dotnet_root / "ThirdPartyNotices.txt", args.destination / "DotNet-ThirdParty.txt")
    copy_wheel_license("PyInstaller", "/COPYING.txt", args.destination / "PyInstaller.txt")
    copy_wheel_license("pywin32", "/win32/License.txt", args.destination / "PyWin32.txt")
    copy_wheel_license("pywin32", "/com/License.txt", args.destination / "PyWin32-COM.txt")


if __name__ == "__main__":
    main()
