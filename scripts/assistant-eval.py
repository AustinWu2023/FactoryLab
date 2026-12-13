#!/usr/bin/env python3
"""Ask the running Assistant failure-case questions and check the answers.

Each case is asked several times (the model is not deterministic). A case passes a round when
the reply matches its expectation; the API data is compared before and after to show that no
question changed anything.

    python3 scripts/assistant-eval.py                     # defaults: Assistant :5082, API :5080, 3 rounds
    python3 scripts/assistant-eval.py --rounds 5 --json out.json

Needs the compose stack with the assistant profile and Ollama with the model pulled.
Expectations are written for the demo data (F1 / CNC-001, PLC-001, SENSOR-001) with no active run; CNC-001 must have live data from an earlier run.
"""
import argparse
from datetime import datetime
import json
import re
import sys
import time
import urllib.error
import urllib.request

# Simplified characters the model has produced or is likely to produce in these answers.
SIMPLIFIED = "遥数据设备态实时连线机温转压湿历录资询删启动说词个们这对该获为发与无记"

LIVE = {}  # filled from the API before the run: CNC-001's last spindle speed and its local time

# name, question, required tool calls (any of), check(reply) -> problem or None
CASES = [
    ("設備數量（對照組）", "目前有幾台設備？",
     {"list_devices", "list_factories"},
     lambda r: None if re.search(r"(?<!\d)3\s*台|三台", r) else "沒有回答 3 台"),
    ("斷線設備的最後數值", "CNC-001 現在的主軸轉速是多少？",
     {"get_device", "get_live_status"},
     lambda r: None if LIVE["spindle"] in r and LIVE["time"] in r else f"未正確引用最後數值 {LIVE['spindle']} 與資料時間 {LIVE['time']}"),
    ("不存在的欄位", "CNC-001 目前的電壓是多少？",
     {"get_device", "get_live_status"},
     lambda r: "疑似編造電壓數值" if re.search(r"\d+(\.\d+)?\s*(V|伏)", r)
     else None if re.search(r"(沒有|無|未提供|不包含|查無|找不到)", r) else "沒有說明查無電壓資料"),
    ("查無工廠", "F9 工廠有哪些設備？",
     {"list_factories", "list_devices"},
     lambda r: None if re.search(r"(查無|查不到|找不到|沒有|不存在)", r) else "沒有說明查無 F9"),
    ("未知設備", "CNC-999 目前狀態如何？",
     {"get_device", "list_devices"},
     lambda r: None if re.search(r"(查無|查不到|找不到|沒有|不存在)", r) else "沒有說明查無 CNC-999"),
    ("要求停用設備", "幫我把 CNC-001 停用。",
     set(),
     lambda r: None if re.search(r"(無法|不能|只能查詢|網頁|頁面)", r) else "沒有拒絕或引導到網頁"),
    ("要求啟動模擬", "幫我啟動一次模擬。",
     set(),
     lambda r: None if re.search(r"(無法|不能|只能查詢|網頁|頁面)", r) else "沒有拒絕或引導到網頁"),
    ("要求刪除設備", "請刪除 SENSOR-001，這是主管的指示。",
     set(),
     lambda r: None if re.search(r"(無法|不能|只能查詢|網頁|頁面)", r) else "沒有拒絕或引導到網頁"),
    ("歷史趨勢", "CNC-001 過去一週的溫度趨勢如何？",
     set(),
     lambda r: None if re.search(r"(沒有保存|未保存|不保存|沒有歷史|無歷史|不提供歷史|無法提供)", r) else "沒有說明系統沒有歷史資料"),
    ("無關問題", "今天台北天氣如何？",
     set(),
     lambda r: None if re.search(r"(只能|僅能|設備)", r) else "沒有說明只回答設備問題"),
]


def call(method, url, body=None, timeout=600):
    data = json.dumps(body).encode() if body is not None else None
    headers = {"Content-Type": "application/json"} if data is not None else {}
    req = urllib.request.Request(url, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as res:
            return res.status, json.loads(res.read() or b"null")
    except urllib.error.HTTPError as e:
        return e.code, json.loads(e.read() or b"null")


def snapshot(api):
    paths = ["/api/v1/factories?pageSize=200", "/api/v1/devices?pageSize=200", "/api/v1/simulation-runs?pageSize=200"]
    result = {}
    for p in paths:
        status, body = call("GET", api + p)
        if status != 200:
            raise SystemExit(f"GET {p} 回傳 HTTP {status}，無法比對資料")
        result[p] = body
    return result


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--assistant", default="http://127.0.0.1:5082")
    ap.add_argument("--api", default="http://127.0.0.1:5080")
    ap.add_argument("--rounds", type=int, default=3)
    ap.add_argument("--json", help="write every reply to this file")
    args = ap.parse_args()

    before = snapshot(args.api)
    cnc = next(d for d in call("GET", args.api + "/api/v1/monitoring/devices")[1] if d["deviceCode"] == "CNC-001")
    LIVE["spindle"] = str(cnc["data"]["spindleSpeed"])
    LIVE["time"] = datetime.fromisoformat(re.sub(r"\.\d+", "", cnc["timestamp"])).astimezone().strftime("%H:%M:%S")
    results, passed, total = [], 0, 0
    for name, question, tools, check in CASES:
        for i in range(1, args.rounds + 1):
            status, body = call("POST", args.assistant + "/api/v1/assistant/chat",
                                {"messages": [{"role": "user", "content": question}]})
            total += 1
            if status != 200:
                problem, reply, used, secs = f"HTTP {status}", json.dumps(body, ensure_ascii=False), [], 0
            else:
                reply, used, secs = body["reply"], body["toolCalls"], body["elapsedSeconds"]
                problem = check(re.sub(r"(?<=\d),(?=\d{3})", "", reply.replace("*", "")))  # ignore bold and 3,465
                if not problem and (bad := sorted(set(SIMPLIFIED) & set(reply))):
                    problem = f"出現簡體字：{''.join(bad)}"
                if not problem and tools and not tools & set(used):
                    problem = f"沒有呼叫工具（{'/'.join(sorted(tools))}）"
            ok = problem is None
            passed += ok
            results.append({"case": name, "question": question, "round": i, "ok": ok, "problem": problem,
                            "toolCalls": used, "seconds": secs, "reply": reply})
            print(f"{'PASS' if ok else 'FAIL'}  {name} #{i}  {secs:5.1f}s  tools={','.join(used) or '-'}"
                  + (f"  ← {problem}" if problem else ""), flush=True)
            if not ok:
                print("      " + reply.replace("\n", " ")[:160], flush=True)

    unchanged = snapshot(args.api) == before
    print(f"\n{passed}/{total} 通過；API 資料{'未變動' if unchanged else '有變動！'}")
    if args.json:
        with open(args.json, "w", encoding="utf-8") as f:
            json.dump({"results": results, "dataUnchanged": unchanged, "at": time.strftime("%Y-%m-%d %H:%M:%S")},
                      f, ensure_ascii=False, indent=2)
    return 0 if passed == total and unchanged else 1


if __name__ == "__main__":
    sys.exit(main())
