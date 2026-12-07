"""Verify regression checkpoints from the Compose replay."""

import json
import sys
from pathlib import Path


def check(actual, expected, label):
    if actual != expected:
        raise AssertionError(f"{label}: expected {expected!r}, got {actual!r}")


if len(sys.argv) != 2:
    print("Usage: python3 tests/verify_replay.py <report.json>", file=sys.stderr)
    sys.exit(2)

report = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
provider = report["AnswerProvider"]

verbatim = report["Verbatim"]
named = report["Named"]
check([write["Active"] for write in verbatim["Writes"]], [
    ["day-1"], ["day-2"], ["day-3"]
], "verbatim active writes")
check([write["Active"] for write in named["Writes"]], [
    ["day-1"], ["day-1", "day-2"], ["day-2", "day-3"]
], "named active writes")
check(verbatim["Reports"]["Ranked"], ["day-3"], "verbatim ranked")
check(verbatim["Reports"]["ServicePacked"], ["day-3"], "verbatim service packed")
check(named["Reports"]["Ranked"], ["day-3", "day-2"], "named ranked")
check(named["Reports"]["ServicePacked"], ["day-3", "day-2"], "named service packed")
check([write["Topics"] for write in verbatim["Writes"]], [
    ["preference:user:general"], ["preference:user:general"], ["preference:user:general"]
], "verbatim topics")
check([write["Topics"] for write in named["Writes"]], [
    ["preference:user:alert_destination"],
    ["preference:user:report_language"],
    ["preference:user:alert_destination"],
], "named topics")
assert "supersedes" in named["Writes"][2]["Edges"], f"expected supersedes edge, got {named['Writes'][2]['Edges']!r}"
check(named["EarlierNamed"], ["day-1"], "named earlier named query")
assert "day-1" not in named["EarlierNatural"], f"unexpected day-1 in named earlier natural: {named['EarlierNatural']!r}"

for arm_name, arm in (("verbatim", verbatim), ("named", named)):
    assert isinstance(arm["Reports"]["ServiceTokens"], int) and arm["Reports"]["ServiceTokens"] > 0, (
        f"{arm_name} ServiceTokens must be positive int, got {arm['Reports']['ServiceTokens']!r}"
    )
    check(arm["RetryCreatedNodes"], 0, f"{arm_name} retry created nodes")
    check(arm["RetryCreatedEdges"], 0, f"{arm_name} retry created edges")
    check(arm["ActiveAfterRetry"], arm["Writes"][-1]["Active"], f"{arm_name} active after retry")
    check(arm["TightRanked"], arm["Reports"]["Ranked"], f"{arm_name} tight ranked")
    check(arm["TightPacked"], [], f"{arm_name} tight packed")
    check([variant["Name"] for variant in arm["Variants"]], ["baseline", "recalled", "oracle"], f"{arm_name} variants")
    baseline, recalled, oracle = arm["Variants"]
    check(baseline["Request"]["IncludedIds"], [], f"{arm_name} baseline included IDs")
    check(recalled["Request"]["IncludedIds"], arm["Reports"]["ServicePacked"], f"{arm_name} recalled included IDs")
    check(oracle["Request"]["IncludedIds"], ["day-2"], f"{arm_name} oracle included IDs")

if provider == "scripted":
    for arm_name, arm in (("verbatim", verbatim), ("named", named)):
        baseline, _, oracle = arm["Variants"]
        check(baseline["Answer"]["Text"], "I don't know.", f"{arm_name} baseline answer")
        check(oracle["Answer"]["Text"], "French.", f"{arm_name} oracle answer")
    check(verbatim["Variants"][1]["Answer"]["Text"], "I don't know.", "verbatim recalled answer")
    check(named["Variants"][1]["Answer"]["Text"], "French.", "named recalled answer")
elif provider.startswith("ollama:"):
    for arm_name, arm in (("verbatim", verbatim), ("named", named)):
        for variant in arm["Variants"]:
            answer = variant["Answer"]
            assert isinstance(answer["Text"], str) and answer["Text"].strip(), (
                f"{arm_name}/{variant['Name']} returned empty answer"
            )
            assert isinstance(answer["InputTokens"], int) and answer["InputTokens"] > 0, (
                f"{arm_name}/{variant['Name']} missing positive InputTokens: {answer['InputTokens']!r}"
            )
            assert isinstance(answer["OutputTokens"], int) and answer["OutputTokens"] > 0, (
                f"{arm_name}/{variant['Name']} missing positive OutputTokens: {answer['OutputTokens']!r}"
            )
else:
    raise AssertionError(f"Unsupported AnswerProvider: {provider!r}")

check([(row["Order"], row["Active"], row["Ranked"]) for row in report["DeliveryOrder"]], [
    ([1, 2, 3], ["day-3"], ["day-3"]),
    ([1, 3, 2], ["day-2", "day-3"], ["day-2", "day-3"]),
    ([3, 1, 2], ["day-1", "day-2", "day-3"], ["day-2", "day-1", "day-3"]),
], "delivery order")
print(f"Replay verified ({provider}): write lifecycle, historical filtering, context budget, retry, and delivery order.")
