"""Feed the same temporary profiles to the real CLI on both operating systems."""
import pathlib
import re
import subprocess
import sys
import tempfile

root = pathlib.Path(__file__).resolve().parents[1]
sample = (root / "shared-config/profiles.xml").read_text(encoding="utf-8")
legacy = re.sub(r' (version="1" |code="[0-9]+")', " ", sample.split("\n", 1)[1])
devices = 'mouse="1" keyboard="1"'
test_cases = [
    ("default", sample, True),
    ("legacy", legacy, True),
    ("custom", sample.replace('monitor=""', 'monitor="Studio &amp; Lab"')
        .replace('code="27"', 'code="18"').replace(devices, 'mouse="0" keyboard="2"'), True),
    ("unlinked", sample.replace(devices, 'mouse="0" keyboard="0"'), True),
    ("opt-in", sample.replace('easySwitch="false"', 'easySwitch="true"'), True),
    ("missing route", re.sub('<input name="DP".*/>', '', sample), False),
    ("extra row", sample.replace('</profiles>', '<input name="DP" mouse="0" keyboard="0"/></profiles>'), False),
    ("unknown option", sample.replace('monitor=', 'typo='), False),
    ("invalid bool", sample.replace('hotkeys="true"', 'hotkeys="TRUE"'), False),
    ("bad version", sample.replace('<profiles version="1"', '<profiles version="2"'), False),
    ("duplicate code", sample.replace('code="17"', 'code="15"'), False),
    ("bad code", sample.replace('code="17"', 'code="256"'), False),
    ("negative", sample.replace('mouse="1"', 'mouse="-1"'), False),
    ("overlap", sample.replace('keyboard="1"', 'keyboard="3"'), False),
    ("HDMI must be manual", sample.replace('keyboard="0"', 'keyboard="2"'), False),
    ("missing slot", sample.replace('mouse="1"', ''), False),
    ("range", sample.replace('keyboard="3"', 'keyboard="4"'), False),
    ("bad name", sample.replace('USB-C', 'USB'), False),
    ("long name", sample.replace('monitor=""', 'monitor="' + 'a' * 129 + '"'), False),
    ("DTD", '<!DOCTYPE profiles>\n' + legacy, False),
    ("truncated", sample[:-6], False),
    ("oversize", sample + ' ' * 65536, False),
]
if __name__ == "__main__":
    program = pathlib.Path(sys.argv[1]).resolve(strict=True)
    with tempfile.TemporaryDirectory() as temp:
        path = pathlib.Path(temp, "test mapping.xml")
        for name, value, expected in test_cases:
            original = value.encode("utf-8")
            path.write_bytes(original)
            run = subprocess.run([program, "--validate-config", path], cwd=temp, capture_output=True, timeout=12)
            if run.returncode not in ((0,) if expected else (1, 2)) or path.read_bytes() != original:
                sys.exit(f"{name} expected valid={expected}, received {run.returncode} or file was modified")
            print("PASS", name)
    print(f"{len(test_cases)} shared XML contract cases passed")
