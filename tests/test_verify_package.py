import io
from pathlib import Path
import stat
import sys
import unittest
from unittest.mock import Mock, patch
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
from verify_package import inventory, verify


def source(content):
    return Mock(stat=Mock(return_value=Mock(st_size=len(content))),
                open=Mock(side_effect=lambda _: io.BytesIO(content)))


def archive(entries):
    output = io.BytesIO()
    with zipfile.ZipFile(output, "w") as package:
        for name, content in entries:
            package.writestr(name, content)
    output.seek(0)
    return output


class PackageTests(unittest.TestCase):
    def test_exact_nested_and_empty_directories(self):
        files = {"app.dll": source(b"app"), "nested/config.json": source(b"{}")}
        verify(archive([("app.dll", b"app"), ("nested/config.json", b"{}"),
                        ("empty/", b"")]), files, {"nested", "empty"})

    def test_altered_missing_extra_and_empty_fail(self):
        files = {"app.dll": source(b"app")}
        for entries in ([("app.dll", b"bad")], [("app.dll", b"long")], [],
                        [("app.dll", b"app"), ("other", b"x")]):
            with self.subTest(entries=entries), self.assertRaises(ValueError):
                verify(archive(entries), files, set())
        with self.assertRaises(ValueError):
            verify(archive([("app.dll", b"app")]), files, {"empty"})
        with self.assertRaises(ValueError):
            verify(archive([("app.dll", b"app"), ("extra/", b"")]), files, set())
        with self.assertRaises(ValueError):
            verify(archive([("app.dll", b"app"), ("empty/", b"data")]), files, {"empty"})
        with self.assertRaises(ValueError):
            verify(archive([]), {}, set())

    def test_unsafe_duplicate_and_case_colliding_paths_fail(self):
        files = {"app.dll": source(b"app"), "APP.DLL": source(b"app")}
        for name in ("../app.dll", "/app.dll", "folder\\app.dll", "C:app.dll",
                     "NUL.txt", "a./app.dll", "a//b", "bad?.dll"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                verify(archive([(name, b"app")]), files, set())
        with self.assertRaises(ValueError):
            verify(archive([("app.dll", b"app"), ("APP.DLL", b"app")]), files, set())
        with self.assertRaises(ValueError):
            verify(archive([("nested/", b""), ("nested/", b"")]), {}, {"nested"})

    def test_alternate_data_stream_paths_are_rejected(self):
        for name in ("app.dll:payload", "nested/config.json:payload",
                     "app.dll:payload:$DATA"):
            with self.subTest(name=name):
                parents = {"nested"} if "/" in name else set()
                files = {name: source(b"app")}
                with self.assertRaisesRegex(ValueError, "Unsafe archive path"):
                    verify(archive([(name, b"app")]), files, parents)

        verify(archive([("nested/config.json", b"app")]),
               {"nested/config.json": source(b"app")}, {"nested"})

    def test_windows_superscript_device_names_are_rejected(self):
        for prefix in ("COM", "lpt"):
            for digit in "\u00b9\u00b2\u00b3":
                for name in (f"{prefix}{digit}.dll", f"{prefix}{digit}/app.dll"):
                    with self.subTest(name=name), self.assertRaises(ValueError):
                        parents = {name.split("/")[0]} if "/" in name else set()
                        verify(archive([(name, b"app")]), {name: source(b"app")}, parents)

        name = "COM\u2074.dll"
        verify(archive([(name, b"app")]), {name: source(b"app")}, set())

    def test_inventory_rejects_windows_superscript_device_name(self):
        root = Path(__file__).resolve().parents[1] / "build"
        entry = Mock()
        entry.name = "LPT\u00b9.config"
        scan = Mock()
        scan.__enter__ = Mock(return_value=iter([entry]))
        scan.__exit__ = Mock(return_value=False)
        with patch("verify_package.os.scandir", return_value=scan), self.assertRaises(ValueError):
            inventory(root)

    def test_windows_device_names_with_extensions_and_spaces_are_rejected(self):
        for name in ("CONIN$.txt", "conout$.dat", "NUL .txt", "com1  .dll",
                     "LPT\u00b2 .txt"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                verify(archive([(name, b"app")]), {name: source(b"app")}, set())

        name = "COM4\u00a0.txt"
        verify(archive([(name, b"app")]), {name: source(b"app")}, set())

    def test_symlink_and_inconsistent_entry_types_fail(self):
        for mode, name in ((stat.S_IFLNK, "app.dll"),
                           (stat.S_IFDIR, "app.dll"), (stat.S_IFREG, "folder/")):
            entry = zipfile.ZipInfo(name)
            entry.create_system = 3
            entry.external_attr = (mode | 0o755) << 16
            with self.subTest(mode=mode), self.assertRaises(ValueError):
                verify(archive([(entry, b"app")]), {"app.dll": source(b"app")}, {"folder"})

    def test_corrupt_content_fails(self):
        data = bytearray(archive([("app.dll", b"app")]).getvalue())
        offset = data.index(b"app", 30 + len("app.dll"))
        data[offset] ^= 1
        with self.assertRaises(zipfile.BadZipFile):
            verify(io.BytesIO(data), {"app.dll": source(b"app")}, set())

    def test_inventory_rejects_link_and_nonregular(self):
        root = Path(__file__).resolve().parents[1] / "build"
        for mode, attributes in ((stat.S_IFLNK, 0), (stat.S_IFREG, 0x400), (stat.S_IFIFO, 0)):
            entry = Mock(name="entry")
            entry.name = "bad"
            entry.stat.return_value = Mock(st_mode=mode, st_file_attributes=attributes)
            scan = Mock()
            scan.__enter__ = Mock(return_value=iter([entry]))
            scan.__exit__ = Mock(return_value=False)
            with self.subTest(mode=mode, attributes=attributes), patch("verify_package.os.scandir", return_value=scan):
                with self.assertRaises(ValueError):
                    inventory(root)

    def test_inventory_rejects_empty_or_missing_root(self):
        root = Path(__file__).resolve().parents[1] / "build"
        scan = Mock()
        scan.__enter__ = Mock(return_value=iter([]))
        scan.__exit__ = Mock(return_value=False)
        with patch("verify_package.os.scandir", return_value=scan), self.assertRaises(ValueError):
            inventory(root)
        with self.assertRaises(OSError):
            inventory(root / "nonexistent-directory")

    def test_inventory_rejects_case_collisions(self):
        root = Path(__file__).resolve().parents[1] / "build"
        entries = []
        for name in ("app.dll", "APP.DLL"):
            entry = Mock()
            entry.name = name
            entry.path = str(root / name)
            entry.stat.return_value = Mock(st_mode=stat.S_IFREG, st_file_attributes=0)
            entries.append(entry)
        scan = Mock()
        scan.__enter__ = Mock(return_value=iter(entries))
        scan.__exit__ = Mock(return_value=False)
        with patch("verify_package.os.scandir", return_value=scan), self.assertRaises(ValueError):
            inventory(root)


if __name__ == "__main__":
    unittest.main()
