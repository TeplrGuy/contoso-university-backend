"""Compare a CI validation ZIP with the tested publish directory."""

import argparse
import hashlib
import os
from pathlib import Path
import stat
import sys
import zipfile


def safe_path(name, directory=False):
    if not name or name.startswith("/") or "\\" in name:
        raise ValueError(f"Unsafe archive path: {name!r}")
    if directory:
        if not name.endswith("/"):
            raise ValueError(f"Invalid directory path: {name!r}")
        name = name[:-1]
    parts = name.split("/")
    reserved = {"CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"}
    reserved.update(f"{prefix}{n}" for prefix in ("COM", "LPT")
                    for n in "123456789\u00b9\u00b2\u00b3")
    for part in parts:
        if (not part or part in (".", "..") or part[-1] in (".", " ")
                or any(ord(char) < 32 or char in '<>:"|?*' for char in part)
                or part.split(".")[0].rstrip(" ").upper() in reserved):
            raise ValueError(f"Unsafe archive path: {name!r}")
    return name


def is_link(info):
    return (stat.S_ISLNK(info.st_mode)
            or bool(getattr(info, "st_file_attributes", 0) & 0x400))


def inventory(root):
    root = Path(root)
    root_info = root.lstat()
    if is_link(root_info) or not stat.S_ISDIR(root_info.st_mode):
        raise ValueError("Publish root is not a real directory")
    files, directories, names = {}, set(), set()

    def visit(folder, prefix=""):
        with os.scandir(folder) as entries:
            for entry in entries:
                relative = f"{prefix}/{entry.name}" if prefix else entry.name
                safe_path(relative)
                key = relative.casefold()
                if key in names:
                    raise ValueError(f"Case-colliding publish path: {relative}")
                names.add(key)
                info = entry.stat(follow_symlinks=False)
                if is_link(info):
                    raise ValueError(f"Linked publish path: {relative}")
                if stat.S_ISDIR(info.st_mode):
                    directories.add(relative)
                    visit(entry.path, relative)
                elif stat.S_ISREG(info.st_mode):
                    files[relative] = Path(entry.path)
                else:
                    raise ValueError(f"Non-regular publish path: {relative}")

    visit(root)
    if not files:
        raise ValueError("Publish directory contains no files")
    return files, directories


def digest(stream):
    result = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        result.update(block)
    return result.digest()


def verify(archive, files, directories):
    seen, archived_files, archived_dirs = set(), set(), set()
    with zipfile.ZipFile(archive) as package:
        for entry in package.infolist():
            if entry.orig_filename != entry.filename:
                raise ValueError("ZIP entry contains a null character")
            directory = entry.is_dir()
            name = safe_path(entry.filename, directory)
            key = name.casefold()
            if key in seen:
                raise ValueError(f"Duplicate or case-colliding ZIP path: {name}")
            seen.add(key)
            kind = stat.S_IFMT(entry.external_attr >> 16)
            if (entry.external_attr & 0x400
                    or kind not in (0, stat.S_IFREG, stat.S_IFDIR)
                    or (directory and kind == stat.S_IFREG)
                    or (not directory and kind == stat.S_IFDIR)):
                raise ValueError(f"Unsupported ZIP entry type: {name}")
            if directory:
                if name not in directories:
                    raise ValueError(f"Unexpected ZIP directory: {name}")
                if entry.file_size:
                    raise ValueError(f"ZIP directory contains data: {name}")
                with package.open(entry) as actual:
                    actual.read()
                archived_dirs.add(name)
            else:
                if name not in files:
                    raise ValueError(f"Unexpected ZIP file: {name}")
                source = files[name]
                if entry.file_size != source.stat().st_size:
                    raise ValueError(f"ZIP file differs: {name}")
                with package.open(entry) as actual, source.open("rb") as expected:
                    if digest(actual) != digest(expected):
                        raise ValueError(f"ZIP file differs: {name}")
                archived_files.add(name)
            parts = name.split("/")
            archived_dirs.update("/".join(parts[:index]) for index in range(1, len(parts)))
    if not archived_files or archived_files != set(files) or archived_dirs != directories:
        raise ValueError("ZIP paths do not match the publish directory")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", required=True, type=Path)
    parser.add_argument("--publish-directory", required=True, type=Path)
    args = parser.parse_args()
    try:
        files, directories = inventory(args.publish_directory)
        verify(args.archive, files, directories)
    except (OSError, ValueError, zipfile.BadZipFile, RuntimeError, EOFError) as error:
        print(f"Package verification failed: {error}", file=sys.stderr)
        return 1
    print("ZIP contents match the tested publish directory.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
