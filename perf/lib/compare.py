"""兩組結果的 A/B 比較：各取中位數，差異不大於離散程度（max-min）時標「無法判定」。"""

import glob
import json
import os
import statistics
import sys

MIN_RUNS = 3


def load(path):
    files = sorted(glob.glob(os.path.join(path, "run-*", "summary.json"))) or [os.path.join(path, "summary.json")]
    runs = []
    for name in files:
        with open(name, encoding="utf-8") as handle:
            runs.append(json.load(handle))
    return runs


def metrics(run):
    result = {}
    for phase in run.get("phases", []):
        if not phase["judged"]:
            continue
        for key in ("rps", "p50", "p95", "p99"):
            result[f"{phase['name']}.{key}"] = phase[key]
    if run.get("sustainable_rps") is not None:
        result["sustainable_rps"] = run["sustainable_rps"]
    if run.get("api_cpu_avg") is not None:
        result["api_cpu_avg_percent"] = run["api_cpu_avg"]
    for path, cost in run.get("cost", {}).items():
        result[f"{path}.sql_per_request"] = cost["sql_per_request"]
        result[f"{path}.allocated_bytes_per_request"] = cost["allocated_bytes_per_request"]
    return result


def collect(runs):
    values = {}
    for run in runs:
        for key, value in metrics(run).items():
            if value is not None:
                values.setdefault(key, []).append(value)
    return values


def main(baseline_path, new_path):
    baseline, new = load(baseline_path), load(new_path)
    before, after = collect(baseline), collect(new)
    print(f"基準 {baseline_path}（{len(baseline)} 次） vs 新 {new_path}（{len(new)} 次）\n")
    print("| 指標 | 基準中位數 | 基準離散 | 新中位數 | 新離散 | 差異 | 判定 |")
    print("|---|---|---|---|---|---|---|")
    for key in sorted(before.keys() & after.keys()):
        a, b = before[key], after[key]
        median_a, median_b = statistics.median(a), statistics.median(b)
        spread_a, spread_b = max(a) - min(a), max(b) - min(b)
        difference = median_b - median_a
        percent = f"{difference / median_a * 100:+.1f}%" if median_a else "-"
        higher_is_better = key.endswith("rps")
        if len(a) < MIN_RUNS or len(b) < MIN_RUNS:
            verdict = f"無法判定（少於 {MIN_RUNS} 次）"
        elif abs(difference) <= max(spread_a, spread_b):
            verdict = "無法判定"
        else:
            verdict = "改善" if (difference > 0) == higher_is_better else "退步"
        print(f"| {key} | {median_a:.2f} | {spread_a:.2f} | {median_b:.2f} | {spread_b:.2f} | "
              f"{difference:+.2f} ({percent}) | {verdict} |")


if __name__ == "__main__":
    main(*sys.argv[1:])
