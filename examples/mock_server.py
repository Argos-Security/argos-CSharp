#!/usr/bin/env python3
"""Strict offline Argos stub for the C# quick start.

Run: python3 examples/mock_server.py 18081
Then: ARGOS_BASE_URL=http://127.0.0.1:18081 dotnet run --project examples/QuickStart
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, HTTPServer

ENV_ID = "11111111-1111-1111-1111-111111111111"


def validate(payload):
    if not isinstance(payload, dict):
        return "payload must be an object"
    if payload.get("schema_version") != 2:
        return "schema_version must be 2"
    event = payload.get("event") or {}
    actor = payload.get("actor") or {}
    for field in ("type", "method", "path"):
        if not isinstance(event.get(field), str) or not event.get(field).strip():
            return f"event.{field} is required"
    if not isinstance(actor.get("ip"), str) or not actor.get("ip").strip():
        return "actor.ip is required"
    return None


class Handler(BaseHTTPRequestHandler):
    def _json(self, status, payload):
        body = json.dumps(payload).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path.startswith("/api/v1/me"):
            self._json(200, {"environment_id": ENV_ID})
        elif self.path.startswith("/api/v1/spec"):
            self._json(200, {"spec": None})
        elif "/blocklist/ip/check" in self.path:
            self._json(200, {"blocked": False, "reason": ""})
        elif self.path.startswith("/health"):
            self._json(200, {"status": "ok"})
        else:
            self._json(404, {"error": "not found"})

    def do_POST(self):
        length = int(self.headers.get("Content-Length", "0"))
        raw = self.rfile.read(length) if length else b""
        if self.headers.get("X-API-Key") is None:
            self._json(401, {"error": "X-API-Key is required"})
            return
        if self.headers.get("X-Environment-ID") is None:
            self._json(400, {"error": "X-Environment-ID is required"})
            return
        try:
            packet = json.loads(raw or b"{}")
        except json.JSONDecodeError:
            self._json(400, {"error": "invalid json"})
            return

        if self.path == "/api/v1/ingest":
            error = validate(packet.get("payload"))
            if error:
                self._json(400, {"error": error})
                return
            self._json(200, {
                "verdict": "ALLOW",
                "event_id": "evt_demo_1",
                "anomaly_score": 0.07,
                "reason": "no threat signals",
            })
        elif self.path == "/api/v1/ingest/batch":
            self._json(200, {"event_ids": ["evt_demo_1"]})
        else:
            self._json(404, {"error": "not found"})

    def log_message(self, fmt, *args):
        sys.stderr.write("[mock-argos] " + (fmt % args) + "\n")


if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 18081
    HTTPServer(("127.0.0.1", port), Handler).serve_forever()
