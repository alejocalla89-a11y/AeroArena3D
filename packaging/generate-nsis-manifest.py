"""Create an uninstall manifest containing only files installed by our package."""

import sys
from pathlib import Path

source, destination = map(Path, sys.argv[1:])
files = sorted(path.relative_to(source) for path in source.rglob("*") if path.is_file())
directories = sorted(
    {parent for file in files for parent in file.parents if parent != Path(".")},
    key=lambda p: (-len(p.parts), str(p)),
)


def nsis_path(path):
    return "$INSTDIR\\" + str(path).replace("/", "\\").replace("$", "$$").replace(
        '"', '$\\"'
    )


lines = [f'  Delete "{nsis_path(path)}"' for path in files]
lines += [f'  RMDir "{nsis_path(path)}"' for path in directories]
destination.write_text("\n".join(lines) + "\n", encoding="utf-8")
