#!/usr/bin/env python3
"""Reject unresolved merge markers in tracked text files."""

import re
import subprocess
import sys
from pathlib import Path


def main():
    root = Path(subprocess.check_output(
        ["git", "rev-parse", "--show-toplevel"], text=True
    ).strip())
    paths = subprocess.check_output(["git", "ls-files", "-z"], cwd=root).split(b"\0")
    marker = re.compile(rb"^(?:<{7,}(?: .*)?|={7,}|>{7,}(?: .*)?|\|{7,}(?: .*)?)$")
    failures = []
    for raw_path in filter(None, paths):
        path = Path(raw_path.decode("utf-8", errors="surrogateescape"))
        target = root / path
        if not target.is_file() or target.is_symlink():
            continue
        data = target.read_bytes()
        if b"\0" in data:
            continue
        for number, line in enumerate(data.splitlines(), 1):
            if marker.fullmatch(line):
                failures.append(f"{path}:{number}: unresolved merge marker")
    if failures:
        print("\n".join(failures), file=sys.stderr)
        return 1
    print("No unresolved merge markers in tracked text files.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
