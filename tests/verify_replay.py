"""Verify regression checkpoints from the default Compose replay."""

import json
import sys
from pathlib import Path


report = json.loads(Path(sys.argv[1]).read_text())
assert report["AnswerProvider"] == "scripted"

verbatim = report["Verbatim"]
named = report["Named"]
assert [write["Active"] for write in verbatim["Writes"]] == [
    ["day-1"], ["day-2"], ["day-3"]
]
assert [write["Active"] for write in named["Writes"]] == [
    ["day-1"], ["day-1", "day-2"], ["day-2", "day-3"]
]
assert "day-2" not in verbatim["Reports"]["Ranked"]
assert "day-2" in named["Reports"]["ServicePacked"]
assert named["EarlierNamed"] == ["day-1"]
assert "day-1" not in named["EarlierNatural"]

for arm in (verbatim, named):
    assert arm["RetryCreatedNodes"] == arm["RetryCreatedEdges"] == 0
    assert arm["ActiveAfterRetry"] == arm["Writes"][-1]["Active"]
    assert arm["TightRanked"] == arm["Reports"]["Ranked"]
    assert arm["TightPacked"] == []
    baseline, recalled, oracle = arm["Variants"]
    assert [variant["Name"] for variant in arm["Variants"]] == ["baseline", "recalled", "oracle"]
    assert baseline["Request"]["IncludedIds"] == []
    assert recalled["Request"]["IncludedIds"] == arm["Reports"]["ServicePacked"]
    assert oracle["Request"]["IncludedIds"] == ["day-2"]
    assert oracle["Answer"]["Text"] == "French."

assert [(row["Order"], row["Active"]) for row in report["DeliveryOrder"]] == [
    ([1, 2, 3], ["day-3"]),
    ([1, 3, 2], ["day-2", "day-3"]),
    ([3, 1, 2], ["day-1", "day-2", "day-3"]),
]
print("Replay verified: write lifecycle, historical filtering, context budget, retry, and delivery order.")
