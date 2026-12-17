"""Synthetic-only end-to-end MCP test; also runnable without an AI client."""
import argparse
import json
import os
import pathlib
import queue
import re
import sqlite3
import subprocess
import tempfile
import threading
import zipfile

DLL = pathlib.Path(__file__).resolve().parent / "bin/Release/net8.0/MiniERP.McpServer.dll"
READ = {"search_customers", "search_articles", "get_customer_quotations", "get_quotation"}
WRITE = {"get_quotation_context", "preview_quotation", "create_quotation", "export_quotation",
         "get_customer", "preview_customer", "create_customer", "preview_customer_contact", "add_customer_contact"}
READ_IN_WRITE = {"get_quotation_context", "preview_quotation", "get_customer",
                 "preview_customer", "preview_customer_contact"}

class Client:
    def __init__(self, directory, write):
        env = dict(os.environ, MINIERP_DATA_DIR=str(directory),
                   MINIERP_ENABLE_QUOTATION_WRITE="1" if write else "0")
        self.process = subprocess.Popen(["dotnet", str(DLL)], env=env, stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, text=True, encoding="utf-8")
        self.responses = queue.Queue()
        self.id = 0
        threading.Thread(target=self.read, daemon=True).start()
    def read(self):
        try:
            for line in self.process.stdout:
                self.responses.put(json.loads(line))
        except Exception as exc:
            self.responses.put(exc)
        finally:
            self.responses.put(EOFError("MCP server stopped"))
    def send(self, message):
        self.process.stdin.write(json.dumps({"jsonrpc": "2.0", **message}) + "\n")
        self.process.stdin.flush()
    def request(self, method, params):
        self.id += 1
        self.send({"id": self.id, "method": method, "params": params})
        while True:
            response = self.responses.get(timeout=60)
            if isinstance(response, Exception):
                raise response
            if response.get("id") == self.id:
                if "error" in response:
                    raise RuntimeError(f"{method}: {response['error']}")
                return response["result"]
    def initialize(self, write):
        self.request("initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                                   "clientInfo": {"name": "minierp-smoke", "version": "1.0"}})
        self.send({"method": "notifications/initialized"})
        tools = self.request("tools/list", {})["tools"]
        assert {x["name"] for x in tools} == READ | (WRITE if write else set()), tools
        assert all(x.get("annotations", {}).get("readOnlyHint") is True
                   for x in tools if x["name"] in READ | READ_IN_WRITE)
    def call(self, name, arguments, fail=False):
        result = self.request("tools/call", {"name": name, "arguments": arguments})
        if fail:
            assert result.get("isError"), f"{name}: expected rejection {result}"
            return
        assert not result.get("isError"), f"{name}: {result}"
        return json.loads(next(x["text"] for x in result["content"] if x["type"] == "text"))
    def __enter__(self):
        return self
    def __exit__(self, *_):
        self.process.stdin.close()
        try:
            self.process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait()
        self.process.stdout.close()

def run(directory):
    subprocess.run(["dotnet", str(DLL), "--seed-demo", str(directory)], check=True)
    with Client(directory, False) as client:
        client.initialize(False)
        customer = client.call("search_customers", {"keyword": "Example Automation"})["results"][0]
        assert client.call("search_articles", {"keyword": "DEMO-RK"})["totalMatches"] == 2
        assert client.call("get_customer_quotations", {"customerId": customer["id"]})["totalMatches"] == 0
        assert not client.call("get_quotation", {"quotationId": 2147483647})["found"]
    print("PASS: read-only isolation and discovery")

    with Client(directory, True) as client:
        client.initialize(True)
        existing = client.call("search_customers", {"keyword": "Example Automation"})["results"][0]
        existing_before = client.call("get_customer", {"customerId": existing["id"]})["customer"]
        assert existing_before["contacts"][0]["name"] == "Alice Example"
        assert not client.call("get_customer", {"customerId": 2147483647})["found"]

        # A previously unknown customer, all through MCP. No direct ERP SQL or generated programs.
        name = "Synthetic New Robotics GmbH"
        new_args = {"name": name, "country": "de", "city": "Berlin",
                    "addressLine1": "Synthetic Street 2", "postalCode": "10115",
                    "contacts": [{"name": "Alice Robotics", "title": "Ms."}]}
        def search_new():
            return client.call("search_customers", {"keyword": name})["results"]
        assert search_new() == []
        client.call("preview_customer", {"name": "  example   automation gmbh "}, fail=True)
        client.call("preview_customer", {"name": " "}, fail=True)
        client.call("preview_customer", {"name": name, "country": "Germany"}, fail=True)
        client.call("preview_customer", {"name": name, "contacts": [{"name": " "}]}, fail=True)
        client.call("preview_customer", {"name": name, "contacts": [{"name": "Alice"}, {"name": "alice"}]}, fail=True)
        client.call("create_customer", {"previewId": "0" * 32, "confirmed": True}, fail=True)
        preview_customer = client.call("preview_customer", new_args)
        stale_customer = client.call("preview_customer", new_args)
        assert not preview_customer["saved"] and preview_customer["customer"]["country"] == "DE"
        assert search_new() == []
        cust_token = preview_customer["previewId"]
        client.call("create_customer", {"previewId": cust_token, "confirmed": False}, fail=True)
        client.call("add_customer_contact", {"previewId": cust_token, "confirmed": True}, fail=True)
        assert search_new() == []
        created = client.call("create_customer", {"previewId": cust_token, "confirmed": True})
        assert created["saved"] and not created["replay"]
        customer = created["customer"]
        assert customer["id"] > 0 and customer["contacts"][0]["id"] > 0
        assert customer["country"] == "DE" and customer["name"] == name
        client.call("create_customer", {"previewId": stale_customer["previewId"], "confirmed": True}, fail=True)
        replay = client.call("create_customer", {"previewId": cust_token, "confirmed": True})
        assert replay["replay"] and replay["customer"]["id"] == customer["id"] and len(search_new()) == 1
        client.call("preview_customer", {"name": name.upper()}, fail=True)
        assert client.call("get_customer", {"customerId": customer["id"]})["customer"] == customer

        cid = customer["id"]
        client.call("preview_customer_contact", {"customerId": cid, "name": "alice robotics"}, fail=True)
        client.call("preview_customer_contact", {"customerId": 2147483647, "name": "No customer"}, fail=True)
        def contact_preview(contact):
            return client.call("preview_customer_contact", {"customerId": cid, "name": contact})
        stale_contact = contact_preview("Stale Contact")
        second = contact_preview("Bob Robotics")
        assert not second["saved"]
        contact_token = second["previewId"]
        client.call("add_customer_contact", {"previewId": contact_token, "confirmed": False}, fail=True)
        client.call("create_customer", {"previewId": contact_token, "confirmed": True}, fail=True)
        assert client.call("get_customer", {"customerId": cid})["customer"] == customer
        appended = client.call("add_customer_contact", {"previewId": contact_token, "confirmed": True})
        assert appended["saved"] and appended["contactId"] > 0
        after = appended["customer"]
        assert len(after["contacts"]) == 2 and after["contacts"][0] == customer["contacts"][0]
        assert {x["name"] for x in after["contacts"]} == {"Alice Robotics", "Bob Robotics"}
        assert {k: v for k, v in after.items() if k != "contacts"} == {k: v for k, v in customer.items() if k != "contacts"}
        client.call("add_customer_contact", {"previewId": stale_contact["previewId"], "confirmed": True}, fail=True)
        again = client.call("add_customer_contact", {"previewId": contact_token, "confirmed": True})
        assert again["replay"] and again["contactId"] == appended["contactId"]
        assert client.call("get_customer", {"customerId": cid})["customer"] == after
        assert client.call("get_customer", {"customerId": existing["id"]})["customer"] == existing_before
        assert len(search_new()) == 1
        print("PASS: new customer, initial and appended contacts, duplicate/stale/replay/approval guards")

        a = client.call("search_articles", {"keyword": "DEMO-RK3568"})["results"][0]
        b = client.call("search_articles", {"keyword": "DEMO-RK3588"})["results"][0]
        context = client.call("get_quotation_context", {"customerId": customer["id"]})
        assert len(context["customer"]["contacts"]) == 2
        args = {"customerId": customer["id"], "userId": context["users"][0]["id"],
                "contactId": appended["contactId"], "currency": "USD",
                "items": [{"articleId": a["id"], "quantity": 10},
                          {"articleId": b["id"], "quantity": 2}]}
        def count():
            return client.call("get_customer_quotations", {"customerId": customer["id"]})["totalMatches"]
        client.call("preview_quotation", dict(args, customerId=2147483647), fail=True)
        client.call("preview_quotation", dict(args, items=[]), fail=True)
        client.call("preview_quotation", dict(args, items=[{"articleId": a["id"], "quantity": -1}]), fail=True)
        client.call("preview_quotation", dict(args, items=[{"articleId": 2147483647, "quantity": 1}]), fail=True)
        client.call("create_quotation", {"previewId": "not-a-token", "confirmed": True}, fail=True)
        stale = client.call("preview_quotation", args)
        assert stale["quotation"]["summary"]["totalAmount"] == 1400
        assert count() == 0 and not stale["saved"]
        with sqlite3.connect(directory / "catalog.db") as db:
            db.execute("UPDATE Articles SET Price = ? WHERE Id = ?", ("770", a["id"]))
        client.call("create_quotation", {"previewId": stale["previewId"], "confirmed": True}, fail=True)
        assert count() == 0
        with sqlite3.connect(directory / "catalog.db") as db:
            db.execute("UPDATE Articles SET Price = ? WHERE Id = ?", ("700", a["id"]))
        fx_preview = client.call("preview_quotation", args)
        settings_path = directory / "settings.json"
        settings = json.loads(settings_path.read_text(encoding="utf-8"))
        settings["CnyPerUsd"] = 8
        settings_path.write_text(json.dumps(settings), encoding="utf-8")
        client.call("create_quotation", {"previewId": fx_preview["previewId"], "confirmed": True}, fail=True)
        assert count() == 0
        settings["CnyPerUsd"] = 7
        settings_path.write_text(json.dumps(settings), encoding="utf-8")
        preview = client.call("preview_quotation", args)
        assert count() == 0 and not (directory / "mcp-exports").exists()
        token = preview["previewId"]
        client.call("create_quotation", {"previewId": token, "confirmed": False}, fail=True)
        assert count() == 0
        saved = client.call("create_quotation", {"previewId": token, "confirmed": True})
        summary = saved["quotation"]["summary"]
        assert saved["saved"] and summary["id"] > 0 and "DEMO" in summary["number"]
        assert summary["totalAmount"] == 1400 and summary["currency"] == "USD"
        assert count() == 1
        again = client.call("create_quotation", {"previewId": token, "confirmed": True})
        assert again["replay"] and again["quotation"]["summary"]["id"] == summary["id"]
        assert count() == 1
        retrieved = client.call("get_quotation", {"quotationId": summary["id"]})
        assert retrieved["totalAmount"] == 1400 and retrieved["items"][0]["unitPrice"] == 100
        assert retrieved["customerId"] == cid
        assert "Bob Robotics" in saved["quotation"]["customerContact"]
        exported = client.call("export_quotation", {"quotationId": summary["id"]})
        pdf = pathlib.Path(exported["pdfPath"])
        xlsx = pathlib.Path(exported["xlsxPath"])
        pdf_bytes = pdf.read_bytes()
        assert pdf_bytes.startswith(b"%PDF")
        # Fixture exercises regular, bold, italic and both CJK faces. A valid
        # PDF is not enough: reject host fallback fonts in the actual file.
        for face in (b"LiberationSans", b"LiberationSans-Bold", b"LiberationSans-Italic",
                     b"NotoSansCJKsc-Regular", b"NotoSansCJKsc-Bold"):
            assert re.search(rb"/(?:[A-Z]{6}\+)?" + re.escape(face) + rb"(?=[\s/<>\[\]()])", pdf_bytes), f"Missing PDF font {face!r}"
        assert b"DejaVuSansMono" not in pdf_bytes
        print("PASS: MCP PDF uses bundled Liberation Sans and Noto Sans CJK SC faces")
        with zipfile.ZipFile(xlsx) as workbook:
            xml = b"".join(workbook.read(name) for name in workbook.namelist()
                           if name.startswith("xl/") and name.endswith(".xml"))
            assert b"DEMO-RK3568" in xml and b"DEMO-RK3588" in xml
            assert b"Synthetic New Robotics GmbH" in xml
        print(f"PASS: reviewed quote {summary['number']}, USD {summary['totalAmount']}, exactly one saved")
        print(f"PDF: {pdf}\nXLSX: {xlsx}")

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--demo-dir", type=pathlib.Path, help="Keep the synthetic ERP and exports in this NEW/EMPTY directory")
    args = parser.parse_args()
    if not DLL.is_file():
        raise SystemExit("Build MiniERP.McpServer in Release first.")
    if args.demo_dir:
        run(args.demo_dir.resolve())
    else:
        with tempfile.TemporaryDirectory(prefix="minierp-mcp-") as temp:
            run(pathlib.Path(temp) / "MiniERP")
