"""run.sh 的輔助子命令：env、observe、diag、pg-report、cost、summarize。只用標準函式庫。"""

import base64
import collections
import hashlib
import hmac
import http.client
import json
import os
import platform
import re
import signal
import subprocess
import sys
import threading
import time

PROJECT = "apikeymgmt-perf"


def sh(*args, check=False):
    result = subprocess.run(args, capture_output=True, text=True)
    if check and result.returncode != 0:
        raise RuntimeError(f"{' '.join(args)}: {result.stderr.strip()}")
    return result.stdout.strip()


def containers(service=None):
    args = ["docker", "ps", "-q", "--filter", f"label=com.docker.compose.project={PROJECT}"]
    if service:
        args += ["--filter", f"label=com.docker.compose.service={service}"]
    return sh(*args).split()


def psql(query):
    return sh("docker", "exec", containers("postgres")[0], "psql", "-U", "postgres", "-d", "apikeymgmt",
              "-X", "-A", "-t", "-c", query, check=True)


def rows(query):
    text = psql(f"SELECT coalesce(json_agg(t), '[]') FROM ({query}) t")
    return json.loads(text)


def write(path, value):
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(value, handle, indent=1, ensure_ascii=False)


def read(path, default=None):
    if not os.path.exists(path):
        return default
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


# ---- env ----

def cpu_model():
    if os.path.exists("/proc/cpuinfo"):
        with open("/proc/cpuinfo", encoding="utf-8") as handle:
            return next((line.split(":", 1)[1].strip() for line in handle if line.startswith("model name")), "")
    return sh("sysctl", "-n", "machdep.cpu.brand_string")


def api_cpu_seconds():
    """API 容器從啟動起累計的 CPU 秒數；讀不到時回 None。"""
    total = 0
    for container in containers("api"):
        text = sh("curl", "-fsS", "-m", "5", "--unix-socket", "/var/run/docker.sock",
                  f"http://localhost/containers/{container}/stats?stream=false&one-shot=true")
        if not text:
            return None
        total += json.loads(text)["cpu_stats"]["cpu_usage"]["total_usage"] / 1e9
    return total


def capture_env(out, profile, replicas, diagnose):
    inspected = []
    for container in containers():
        info = json.loads(sh("docker", "inspect", container))[0]
        host = info["HostConfig"]
        inspected.append({
            "service": info["Config"]["Labels"].get("com.docker.compose.service"),
            "image": info["Config"]["Image"],
            "imageId": info["Image"],
            "cpus": host["NanoCpus"] / 1e9 or "unlimited",
            "memory": host["Memory"] or "unlimited",
            "cpuset": host["CpusetCpus"],
        })
    write(os.path.join(out, "env.json"), {
        "time": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
        "host": {"os": platform.platform(), "cpus": os.cpu_count(),
                 "cpu": cpu_model(),
                 "memory": sh("sysctl", "-n", "hw.memsize")},
        "docker": json.loads(sh("docker", "info", "--format",
                                '{"cpus":{{.NCPU}},"memory":{{.MemTotal}},"version":"{{.ServerVersion}}"}')),
        "commit": sh("git", "rev-parse", "HEAD"),
        "dirty": sh("git", "status", "--porcelain", "--", "backend", "frontend", "perf") != "",
        "profile": profile,
        "replicas": int(replicas),
        "diagnose": diagnose == "1",
        "postgres": {name: os.environ.get(variable, default) for name, variable, default in (
            ("max_connections", "PERF_PG_MAX_CONNECTIONS", "100"),
            ("shared_buffers", "PERF_PG_SHARED_BUFFERS", "128MB"))},
        "containers": inspected,
    })


# ---- observe ----

DB_SAMPLE = """
SELECT json_build_object(
 'connections', (SELECT coalesce(json_agg(t), '[]') FROM (SELECT coalesce(state,'-') AS state,
    coalesce(wait_event_type,'CPU') AS wait_type, coalesce(wait_event,'-') AS wait, count(*) AS n
    FROM pg_stat_activity WHERE datname='apikeymgmt' AND pid <> pg_backend_pid() GROUP BY 1,2,3) t),
 'locks_waiting', (SELECT count(*) FROM pg_locks WHERE NOT granted),
 'outbox_pending', (SELECT count(*) FROM "OutboxMessages" WHERE "ProcessedAt" IS NULL AND "DeadLetteredAt" IS NULL),
 'outbox_dead', (SELECT count(*) FROM "OutboxMessages" WHERE "DeadLetteredAt" IS NOT NULL),
 'nonces', (SELECT count(*) FROM "SignatureNonces"),
 'usage_recorded', (SELECT coalesce(sum("Requests"),0) FROM "UsageMinuteBuckets"),
 'db_bytes', pg_database_size('apikeymgmt'))
"""


def observe(out, interval):
    stop = threading.Event()
    signal.signal(signal.SIGTERM, lambda *_: stop.set())
    signal.signal(signal.SIGINT, lambda *_: stop.set())
    tick, last = 0, False
    with open(os.path.join(out, "observe.jsonl"), "a", encoding="utf-8") as handle:
        while True:
            sample = {"t": time.time()}
            ids = containers()
            try:
                stats = sh("docker", "stats", "--no-stream", "--format", "{{json .}}", *ids) if ids else ""
                sample["containers"] = [json.loads(line) for line in stats.splitlines()]
                sample["restarts"] = sh("docker", "inspect", "--format",
                                        "{{.Name}} {{.RestartCount}} {{.State.OOMKilled}}", *ids).splitlines()
                sample["api_cpu_seconds"] = api_cpu_seconds()
                sample["db"] = json.loads(psql(DB_SAMPLE))
                redis = containers("redis")
                if redis:
                    memory = sh("docker", "exec", redis[0], "redis-cli", "info", "memory")
                    found = re.search(r"used_memory:(\d+)", memory)
                    sample["redis_bytes"] = int(found.group(1)) if found else None
                rabbit = containers("rabbitmq")
                if rabbit and tick % 6 == 0:
                    queues = sh("docker", "exec", rabbit[0], "rabbitmqctl", "-q", "list_queues",
                                "name", "messages", "--no-table-headers")
                    sample["queues"] = dict(line.split("\t") for line in queues.splitlines() if "\t" in line)
            except (RuntimeError, ValueError, IndexError) as error:
                # 相依服務停機情境中觀測本身也會失敗，照實記錄。
                sample["error"] = str(error)[:200]
            handle.write(json.dumps(sample) + "\n")
            handle.flush()
            tick += 1
            if last:
                return
            # 收到停止訊號後再取最後一筆，落盤後的數字才算得到。
            last = stop.wait(interval)


# ---- diagnostics ----

COUNTERS = ("System.Runtime,Microsoft.AspNetCore.Hosting,Microsoft.AspNetCore.Server.Kestrel,"
            "Npgsql,ApiKeyManagement.Signatures")


def duration(seconds):
    return time.strftime("00:%H:%M:%S", time.gmtime(seconds))


def sidecar(name, target, out, tool, *args):
    sh("docker", "rm", "-f", name)
    # sidecar 必須與 API 同一個帳號才碰得到診斷 socket；Linux 上它不是這個目錄的擁有者。
    os.chmod(out, 0o777)
    sh("docker", "run", "-d", "--name", name, f"--pid=container:{target}", "--volumes-from", target,
       "--user", "1654", "-e", "HOME=/tmp", "--network", "none",
       "--cpuset-cpus", os.environ.get("PERF_CPUSET_LOAD", "12-15"),
       "-v", f"{out}:/out", "--entrypoint", f"/tools/{tool}", "apikeymgmt-perf/diag:local", *args, check=True)


def wait_sidecar(name):
    code = sh("docker", "wait", name)
    logs = subprocess.run(["docker", "logs", name], capture_output=True, text=True)
    sh("docker", "rm", "-f", name)
    output = (logs.stdout + logs.stderr)[-800:]
    if code != "0":
        print(f"{name} exited {code}: {output}", file=sys.stderr)
    return output


def counters_sidecar(name, target, out, filename, seconds):
    sidecar(name, target, out, "dotnet-counters", "collect", "-p", "1", "--format", "json",
            "--refresh-interval", "1", "--duration", duration(seconds), "--counters", COUNTERS,
            "-o", f"/out/{filename}")


# 取樣包含閒置等待中的執行緒，不濾掉的話熱點清單全是等待。
IDLE_FRAMES = re.compile(r"WaitNative|WaitOne|Monitor\.Wait|Sys\.Read|SemaphoreSlim\.Wait|SpinWait|EpollWait|Missing Symbol")


def without_waits(report):
    kept, rank = [], 0
    for line in report.splitlines():
        found = re.match(r"\s*\d+\.\s+(.*)", line)
        if not found:
            kept.append(line.replace("Top 100 ", "Top 30 "))
        elif not IDLE_FRAMES.search(line) and rank < 30:
            rank += 1
            kept.append(f"{rank}. {found.group(1)}")
    return "\n".join(kept)


def diagnose(out, delay, seconds):
    time.sleep(float(delay))
    out = os.path.join(out, "diag")
    os.makedirs(out, exist_ok=True)
    apis = containers("api")
    names = []
    for index, target in enumerate(apis, 1):
        name = f"{PROJECT}-diag-counters-{index}"
        counters_sidecar(name, target, out, f"counters-{index}.json", float(seconds) + 5)
        names.append(name)
    trace = f"{PROJECT}-diag-trace"
    sidecar(trace, apis[0], out, "dotnet-trace", "collect", "-p", "1", "--profile", "cpu-sampling",
            "--duration", duration(float(seconds)), "-o", "/out/trace.nettrace")
    for name in [trace, *names]:
        wait_sidecar(name)
    for label, extra in (("exclusive", []), ("inclusive", ["--inclusive"])):
        report = sh("docker", "run", "--rm", "--user", "1654", "-e", "HOME=/tmp", "-v", f"{out}:/out",
                    "--entrypoint", "/tools/dotnet-trace", "apikeymgmt-perf/diag:local",
                    "report", "/out/trace.nettrace", "topN", "-n", "100", *extra)
        with open(os.path.join(out, f"hotspots-{label}.txt"), "w", encoding="utf-8") as handle:
            handle.write(without_waits(report) + "\n")


def allocations(out, delay, seconds):
    """追蹤配置，列出每一筆 LOH 配置的型別與呼叫位置。"""
    time.sleep(float(delay))
    out = os.path.join(out, "diag")
    os.makedirs(out, exist_ok=True)
    name = f"{PROJECT}-diag-alloc"
    # GC keyword（0x1）、Verbose：每配置約 100 KB 取一筆，大型物件另計，不會漏。
    sidecar(name, containers("api")[0], out, "dotnet-trace", "collect", "-p", "1",
            "--providers", "Microsoft-Windows-DotNETRuntime:0x1:5",
            "--duration", duration(float(seconds)), "-o", "/out/alloc.nettrace")
    wait_sidecar(name)
    report = sh("docker", "run", "--rm", "--user", "1654", "-e", "HOME=/tmp", "-v", f"{out}:/out",
                "--entrypoint", "dotnet", "apikeymgmt-perf/diag:local",
                "/tools/allocation-report/AllocationReport.dll", "/out/alloc.nettrace", check=True)
    with open(os.path.join(out, "allocations.txt"), "w", encoding="utf-8") as handle:
        handle.write(report + "\n")
    print(report)


# ---- pg report ----

PG_REPORTS = {
    "top_by_time": """SELECT calls, round(total_exec_time::numeric,1) AS total_ms,
        round(mean_exec_time::numeric,3) AS mean_ms, rows, left(regexp_replace(query,'\\s+',' ','g'),300) AS query
        FROM pg_stat_statements ORDER BY total_exec_time DESC LIMIT 20""",
    "top_by_calls": """SELECT calls, round(mean_exec_time::numeric,3) AS mean_ms,
        left(regexp_replace(query,'\\s+',' ','g'),300) AS query FROM pg_stat_statements ORDER BY calls DESC LIMIT 20""",
    "tables": """SELECT relname, seq_scan, seq_tup_read, idx_scan, n_live_tup, n_dead_tup, n_tup_ins, n_tup_upd,
        n_tup_hot_upd, autovacuum_count, autoanalyze_count, last_autovacuum
        FROM pg_stat_user_tables ORDER BY seq_tup_read DESC""",
    "unused_indexes": """SELECT relname, indexrelname, pg_relation_size(indexrelid) AS bytes
        FROM pg_stat_user_indexes WHERE idx_scan = 0 ORDER BY 3 DESC""",
    "wal": "SELECT wal_records, wal_fpi, wal_bytes, wal_buffers_full FROM pg_stat_wal",
    "database": """SELECT xact_commit, xact_rollback, blks_hit, blks_read, temp_files, temp_bytes, deadlocks
        FROM pg_stat_database WHERE datname='apikeymgmt'""",
}


def pg_report(out):
    try:
        rows("SELECT 1 AS ok")
    except RuntimeError as error:
        if "too many clients" not in str(error):
            raise
        # 超載時 API 會佔滿全部連線；量測已結束，停掉它才讀得到統計。
        print("perf.py: 資料庫連線已滿，停止 API 後再取統計", file=sys.stderr)
        sh("docker", "stop", *containers("api"), check=True)
    write(os.path.join(out, "pg.json"), {name: rows(query) for name, query in PG_REPORTS.items()})


# ---- per-request cost ----

def b64url(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def gateway_token():
    head = b64url(json.dumps({"alg": "HS256", "typ": "JWT"}).encode())
    body = b64url(json.dumps({"sub": "perf-cost", "role": "KeyValidator", "iat": int(time.time()), "exp": int(time.time()) + 3600}).encode())
    key = base64.b64decode(os.environ["PERF_JWT_KEY"])
    return f"{head}.{body}." + b64url(hmac.new(key, f"{head}.{body}".encode(), hashlib.sha256).digest())


class Client:
    def __init__(self):
        self.api = http.client.HTTPConnection("127.0.0.1", int(os.environ.get("PERF_LB_PORT", "18880")), timeout=30)
        self.headers = {"Authorization": f"Bearer {gateway_token()}", "Content-Type": "application/json"}

    def validate(self, body):
        self.api.request("POST", "/api/internal/v1/validate-key", body, self.headers)
        response = self.api.getresponse()
        result = json.loads(response.read())
        if response.status != 200 or result.get("valid") is not True:
            raise RuntimeError(f"unexpected response {response.status}: {result}")


def signed_bodies(count):
    signer = http.client.HTTPConnection("127.0.0.1", int(os.environ.get("PERF_SIGNER_PORT", "18881")), timeout=60)
    result = []
    while len(result) < count:
        signer.request("GET", f"/batch?n={min(500, count - len(result))}")
        result += signer.getresponse().read().decode().splitlines()
    return result


def allocated(path):
    events = read(path, {"Events": []})["Events"]
    return sum(e["value"] for e in events
               if "gc.heap.total_allocated" in e["name"] or e["name"].startswith("Allocation Rate"))


def redis_calls():
    text = sh("docker", "exec", containers("redis")[0], "redis-cli", "info", "commandstats")
    return {name: int(calls) for name, calls in re.findall(r"cmdstat_(\S+?):calls=(\d+)", text)
            if name not in ("info", "config|resetstat", "ping")}


def statements_for(client, body):
    """開 log_statement=all 送一個請求，回傳資料庫實際收到的敘述。"""
    psql("ALTER SYSTEM SET log_statement = 'all'")
    psql("SELECT pg_reload_conf()")
    time.sleep(1)
    marker = f"cost-{time.time_ns()}"
    psql(f"SELECT '{marker}-begin'")
    client.validate(body)
    time.sleep(0.5)
    psql(f"SELECT '{marker}-end'")
    time.sleep(0.5)
    psql("ALTER SYSTEM RESET log_statement")
    psql("SELECT pg_reload_conf()")
    logs = subprocess.run(["docker", "logs", "--since", "60s", containers("postgres")[0]],
                          capture_output=True, text=True)
    lines = (logs.stdout + logs.stderr).splitlines()
    begin = max(i for i, line in enumerate(lines) if f"{marker}-begin" in line)
    end = max(i for i, line in enumerate(lines) if f"{marker}-end" in line)
    return [match.group(1)[:200] for line in lines[begin + 1:end]
            if (match := re.search(r"LOG:\s+(?:statement|execute [^:]+): (.*)", line))]


# 每請求成本的上限。往返次數是 ADR-038 Implementation Rule 1；配置比實測值多一成左右。
# 變多不一定是錯，但要是刻意的：先量 A/B（docs/performance.md），再改這裡。
COST_LIMITS = {
    "bearer_success": {"db_round_trips": 1, "sql_per_request": 1, "redis_commands_per_request": 0,
                       "allocated_bytes_per_request": 52_000},
    "signature_success": {"db_round_trips": 2, "sql_per_request": 2, "redis_commands_per_request": 0,
                          "allocated_bytes_per_request": 73_000},
}


def cost_problems(result):
    problems = []
    for path, limits in COST_LIMITS.items():
        for name, limit in limits.items():
            value = result[path][name]
            # 取樣期間偶有別的查詢混入，次數容許 2%。
            if value > limit * 1.02 + 0.02:
                problems.append(f"{path}.{name} = {value:.2f}，上限 {limit}")
        if result[path]["allocated_bytes_per_request"] <= 0:
            problems.append(f"{path} 沒有量到配置，診斷沒有運作")
    return problems


def cost(out, count, window):
    count, window = int(count), int(window)
    bearer_path = os.path.join(os.path.dirname(__file__), "..", "results", "data", "bearer.txt")
    with open(bearer_path, encoding="utf-8") as handle:
        keys = [line.strip() for _, line in zip(range(count), handle)]
    bearer = [json.dumps({"apiKey": keys[i % len(keys)], "sourceIp": "203.0.113.10",
                          "requestedScope": "orders:read", "environment": "Production"}) for i in range(count)]
    api = containers("api")[0]
    client = Client()
    for body in bearer[:200] + signed_bodies(200):
        client.validate(body)

    def measure_window(label, bodies):
        name = f"{PROJECT}-diag-cost"
        counters_sidecar(name, api, out, f"counters-{label}.json", window)
        time.sleep(3)
        started = time.time()
        for body in bodies:
            client.validate(body)
        elapsed = time.time() - started
        output = wait_sidecar(name)
        if not os.path.exists(os.path.join(out, f"counters-{label}.json")):
            sys.exit(f"cost: {label} 沒有取樣結果：{output}")
        if elapsed > window - 5:
            # 沒取樣到的請求會讓配置看起來變少：這次量測無效，不能當作通過。
            sys.exit(f"cost: {label} took {elapsed:.0f}s, window {window}s is too short")
        return allocated(os.path.join(out, f"counters-{label}.json"))

    idle = measure_window("idle", [])
    result = {}
    for label, make in (("bearer_success", lambda: bearer), ("signature_success", lambda: signed_bodies(count))):
        bodies = make()
        total = measure_window(label, bodies)
        # SQL 與 Redis 另跑一輪，避免量到取樣期間的其他查詢。
        bodies = make()
        psql("SELECT pg_stat_statements_reset()")
        sh("docker", "exec", containers("redis")[0], "redis-cli", "config", "resetstat")
        for body in bodies:
            client.validate(body)
        redis = redis_calls()
        statements = rows("""SELECT calls, left(regexp_replace(query,'\\s+',' ','g'),200) AS query
            FROM pg_stat_statements WHERE query NOT ILIKE '%pg_stat_statements%' ORDER BY calls DESC""")
        sample = statements_for(client, make()[0])
        result[label] = {
            "requests": count,
            # DISCARD ALL 是連線歸還後的重置，與下一個指令同一個封包送出，不另算往返。
            "sql_per_request": sum(s["calls"] for s in statements if s["query"] != "DISCARD ALL") / count,
            "resets_per_request": sum(s["calls"] for s in statements if s["query"] == "DISCARD ALL") / count,
            "db_statements_one_request": sample,
            "db_round_trips": sum(1 for s in sample if s != "DISCARD ALL"),
            "redis_commands_per_request": sum(redis.values()) / count,
            "allocated_bytes_per_request": max(total - idle, 0) / count,
            "statements": statements,
        }
    write(os.path.join(out, "cost.json"), result)
    write(os.path.join(out, "summary.json"), {"scenario": "cost", "cost": result})
    lines = ["# 每請求成本", "", "| 路徑 | SQL 次數 | DB 往返 | DISCARD ALL | Redis 指令 | 配置 bytes |",
             "|---|---|---|---|---|---|"]
    lines += [f"| {k} | {v['sql_per_request']:.2f} | {v['db_round_trips']} | {v['resets_per_request']:.2f} | "
              f"{v['redis_commands_per_request']:.2f} | {v['allocated_bytes_per_request']:.0f} |"
              for k, v in result.items()]
    for k, v in result.items():
        lines += ["", f"## {k} 的資料庫敘述", ""] + [f"{i}. `{s}`" for i, s in enumerate(v["db_statements_one_request"], 1)]
    with open(os.path.join(out, "summary.md"), "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    print("\n".join(lines[:6]))
    problems = cost_problems(result)
    if problems:
        sys.exit("cost: 每請求成本超過上限\n  " + "\n  ".join(problems))


# ---- summarize ----

OUTCOMES = ("out_5xx", "out_502_504", "out_429", "out_timeout", "out_conn_error", "out_wrong_content")


# 與 k6/main.js 的 dropLimit 相同。
MAX_DROP_RATE = 0.001


def percent(text):
    return float(text.rstrip("%") or 0)


def summarize(out, k6_exit):
    k6 = read(os.path.join(out, "k6.json"))
    samples = []
    path = os.path.join(out, "observe.jsonl")
    if os.path.exists(path):
        with open(path, encoding="utf-8") as handle:
            samples = [json.loads(line) for line in handle if line.strip()]

    peaks = {}
    for sample in samples:
        for c in sample.get("containers", []):
            entry = peaks.setdefault(c["Name"], {"cpu": [], "memory": ""})
            entry["cpu"].append(percent(c["CPUPerc"]))
            entry["memory"] = c["MemUsage"]
    resources = {name: {"cpu_avg": sum(e["cpu"]) / len(e["cpu"]), "cpu_max": max(e["cpu"]),
                        "memory_last": e["memory"]} for name, e in peaks.items()}
    api_cpu = [v["cpu_avg"] for name, v in resources.items() if "-api-" in name]

    db = [s["db"] for s in samples if "db" in s]
    database = {}
    if db:
        for key in ("locks_waiting", "outbox_pending", "outbox_dead", "nonces", "db_bytes"):
            database[key] = {"max": max(d[key] for d in db), "last": db[-1][key]}
        database["connections_max"] = max(sum(c["n"] for c in d["connections"]) for d in db)
        waits = {}
        for d in db:
            for c in d["connections"]:
                if c["state"] == "active":
                    key = f"{c['wait_type']}:{c['wait']}"
                    waits[key] = waits.get(key, 0) + c["n"]
        database["active_wait_samples"] = dict(sorted(waits.items(), key=lambda kv: -kv[1])[:10])
        database["usage_recorded_delta"] = db[-1]["usage_recorded"] - db[0]["usage_recorded"]

    summary = {
        "scenario": None, "k6_exit": int(k6_exit), "phases": [], "resources": resources,
        "api_cpu_avg": sum(api_cpu) / len(api_cpu) if api_cpu else None,
        "database": database,
        "restarts": samples[-1].get("restarts", []) if samples else [],
        "api_log": read(os.path.join(out, "api_log.json")),
    }
    lines = []
    if k6:
        metrics = k6["data"]["metrics"]

        def values(name):
            return metrics.get(name, {}).get("values", {})

        summary["scenario"] = k6["meta"]["scenario"]
        for phase in k6["meta"]["phases"]:
            tag = "{phase:%s}" % phase["name"]
            kind = {"consoleTraffic": "console", "lbProbe": "probe"}.get(phase.get("exec"), "validate")
            latency, count = values(f"{kind}_ms{tag}"), values(f"{kind}_reqs{tag}").get("count", 0)
            entry = {
                "name": phase["name"], "judged": phase.get("judged", True), "target_rps": phase["rate"],
                "seconds": phase["seconds"], "rps": count / phase["seconds"],
                "p50": latency.get("med"), "p95": latency.get("p(95)"), "p99": latency.get("p(99)"),
                "max": latency.get("max"), "error_rate": values(f"{kind}_err{tag}").get("rate"),
                "dropped": values("dropped_iterations{scenario:%s}" % phase["name"]).get("count", 0),
                "outcomes": {n: values(n + tag).get("count", 0) for n in OUTCOMES if values(n + tag).get("count")},
            }
            if phase.get("byType"):
                entry["by_type"] = {}
                for t in phase["byType"]:
                    v = values("validate_ms{phase:%s,type:%s}" % (phase["name"], t))
                    entry["by_type"][t] = {"requests": v.get("count"), "p50": v.get("med"), "p80": v.get("p(80)"),
                                             "p95": v.get("p(95)"), "p99": v.get("p(99)")}
            if phase.get("adminRate"):
                admin = values(f"admin_ms{tag}")
                entry["admin"] = {"requests": values(f"admin_reqs{tag}").get("count", 0),
                                  "p95": admin.get("p(95)"), "p99": admin.get("p(99)"),
                                  "error_rate": values(f"admin_err{tag}").get("rate")}
            if phase.get("exportRate"):
                entry["export"] = {"requests": values(f"export_reqs{tag}").get("count", 0),
                                   "error_rate": values(f"export_err{tag}").get("rate")}
            summary["phases"].append(entry)

        if summary["scenario"] in ("breakpoint", "lb"):
            sustainable = None
            for p in [p for p in summary["phases"] if p["judged"]]:
                passed = (p["p99"] is not None and p["p99"] < 50 and (p["error_rate"] or 0) <= 0.001
                          and p["dropped"] <= p["target_rps"] * p["seconds"] * MAX_DROP_RATE)
                if not passed:
                    break
                sustainable = p["target_rps"]
            summary["sustainable_rps"] = sustainable
        recorded = [values("validate_reqs{type:%s}" % t).get("count", 0) for t in ("bearer", "signature", "scope")]
        summary["telemetry_expected_min"] = sum(recorded)
        spent = [s["api_cpu_seconds"] for s in samples if s.get("api_cpu_seconds")]
        requests = sum(values("validate_reqs{type:%s}" % t).get("count", 0)
                       for t in ("bearer", "signature", "scope", "invalid"))
        # 含暖機與背景工作；只供觀察趨勢（ADR-053）。
        summary["api_cpu_ms_per_request"] = (
            (spent[-1] - spent[0]) * 1000 / requests if len(spent) > 1 and requests else None)
        summary["signature_broken"] = values("signature_broken").get("count", 0)
        summary["export_limit_rejected"] = values("export_limit_rejected").get("count", 0)
        summary["checks"] = values("checks")

        def fmt(v, digits=1):
            return "-" if v is None else f"{v:.{digits}f}"

        lines = [f"# {summary['scenario']}（k6 exit {k6_exit}）", ""]
        if summary["signature_broken"]:
            lines += [f"**本次測試無效**：簽章被判無效或重放 {summary['signature_broken']} 次。", ""]
        if "sustainable_rps" in summary:
            lines += [f"可持續上限：{summary['sustainable_rps']} RPS", ""]
        if summary["scenario"] == "smoke":
            checks = summary["checks"]
            lines += [f"checks：{checks.get('passes')} 通過、{checks.get('fails')} 失敗", ""]
        else:
            lines += ["| 階段 | 目標 RPS | 實際 RPS | P50 | P95 | P99 | 錯誤率 | 丟棄 | 結果分類 |", "|---" * 9 + "|"]
            lines += [f"| {p['name']}{'' if p['judged'] else ' *'} | {p['target_rps']:.0f} | {p['rps']:.0f} | "
                      f"{fmt(p['p50'])} | {fmt(p['p95'])} | {fmt(p['p99'])} | {fmt(p['error_rate'], 4)} | "
                      f"{p['dropped']} | {p['outcomes'] or ''} |" for p in summary["phases"]]
            lines += ["", "`*` 不套用通過門檻。"]
            for p in [p for p in summary["phases"] if "by_type" in p]:
                lines += ["", "| 類型 | 請求數 | P50 | P80 | P95 | P99 |", "|---" * 6 + "|"]
                lines += [f"| {t} | {v['requests']} | {fmt(v['p50'], 2)} | {fmt(v['p80'], 2)} | {fmt(v['p95'])} | "
                          f"{fmt(v['p99'])} |" for t, v in p["by_type"].items()]
                lines += ["", f"API 每請求 CPU：{fmt(summary['api_cpu_ms_per_request'], 2)} ms"]
                # 尾端不擋合併，但要有人看到。
                if os.environ.get("GITHUB_ACTIONS") and p["p99"] is not None and (p["p95"] >= 15 or p["p99"] >= 50):
                    print(f"::warning title=Slow tail::P95 {p['p95']:.1f} ms, P99 {p['p99']:.1f} ms. The runner may have "
                          "stalled; if this change touches the validation path, measure before and after (ADR-038 Rule 8).")
            for p in summary["phases"]:
                for extra in ("admin", "export"):
                    if extra in p:
                        lines.append(f"- {p['name']} {extra}: {p[extra]}")
    lines += ["", "## 資源（docker stats）", "", "| 容器 | CPU 平均 % | CPU 最大 % | 記憶體（最後） |", "|---|---|---|---|"]
    lines += [f"| {n} | {v['cpu_avg']:.0f} | {v['cpu_max']:.0f} | {v['memory_last']} |"
              for n, v in sorted(resources.items())]
    lines += ["", "## 資料庫與積壓", "", "```json", json.dumps(database, indent=1), "```",
              f"遙測：至少應記錄 {summary.get('telemetry_expected_min', '-')}，"
              f"實際 {database.get('usage_recorded_delta', '-')}（短少即為丟棄或尚未落盤）。",
              f"API log：{summary['api_log']}", f"重啟／OOM：{summary['restarts']}"]
    write(os.path.join(out, "summary.json"), summary)
    with open(os.path.join(out, "summary.md"), "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    print("\n".join(lines))


def api_log(out, since):
    total_lines = total_bytes = errors = 0
    samples = collections.Counter()
    for container in containers("api"):
        logs = subprocess.run(["docker", "logs", "--since", since, container], capture_output=True)
        text = logs.stdout + logs.stderr
        total_lines += text.count(b"\n")
        total_bytes += len(text)
        # 舊版是純文字，之後是一行一筆 JSON。
        errors += len(re.findall(rb'^(?:fail|crit):|"LogLevel":"(?:Error|Critical)"', text, re.MULTILINE))
        for message in re.findall(rb'"LogLevel":"(?:Error|Critical)".{0,400}', text):
            samples[message[:160].decode(errors="replace")] += 1
    write(os.path.join(out, "api_log.json"), {
        "lines": total_lines, "bytes": total_bytes, "errors": errors, "samples": samples.most_common(5)})


if __name__ == "__main__":
    command, *arguments = sys.argv[1:]
    commands = {
        "env": capture_env, "allocations": allocations, "observe": lambda o, i: observe(o, float(i)), "diag": diagnose,
        "pg-report": pg_report, "cost": cost, "summarize": summarize, "api-log": api_log,
    }
    commands[command](*arguments)
