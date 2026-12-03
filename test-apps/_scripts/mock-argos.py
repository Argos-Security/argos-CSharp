#!/usr/bin/env python3
"""Hermetic stand-in for the Argos gateway, used by the CI integration job.

The integration job must not depend on the hosted API: CI has no durable
credentials and egress to api.argossecops.com is not guaranteed. This mock
implements just enough of the contract for the test apps:

  GET  /api/v1/me                                  -> environment id
  GET  /api/v1/spec                                -> OpenAPI spec (JSON)
  GET  /api/v1/admin/blocklist/ip/check            -> {"blocked": false}
  GET  /api/v1/admin/blocklist/user/check          -> {"blocked": false}
  POST /api/v1/ingest                              -> 403 BLOCK on XSS, else ALLOW
  POST /api/v1/ingest/batch                        -> {"events": [...]}
  GET  /health                                     -> readiness probe

Every /api/v1 route requires a non-empty X-API-Key, mirroring the real
gateway (401 otherwise) so a misconfigured demo fails loudly.

Usage:  mock-argos.py [port]        (default: $MOCK_PORT or 18700)
"""

import json
import os
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse

# Payloads the real ML engine scores as hostile. Kept deliberately narrow so
# the smoke test's benign body ("hello") stays ALLOW.
XSS_MARKERS = ("<script", "javascript:", "onerror=", "onload=")

# System.Text.Json escapes HTML-sensitive characters (\\u003C for '<'), so the
# wire body is not plain text. Un-escape those before matching.
JSON_HTML_ESCAPES = (
    ("\\u003c", "<"),
    ("\\u003e", ">"),
    ("\\u0026", "&"),
    ("\\u0027", "'"),
    ("\\u0022", '"'),
)


def is_hostile(raw: str) -> bool:
    text = raw.lower()
    for escaped, char in JSON_HTML_ESCAPES:
        text = text.replace(escaped, char)
    return any(marker in text for marker in XSS_MARKERS)

SPEC = {
    "openapi": "3.0.3",
    "info": {"title": "Argos Test Todo API (mock)", "version": "1.0.0"},
    "paths": {
        "/": {"get": {"responses": {"200": {"description": "Health probe"}}}},
        "/api/todos": {
            "get": {"responses": {"200": {"description": "List todos"}}},
            "post": {"responses": {"200": {"description": "Create todo"}}},
        },
    },
}

EXCLUDED_FROM_API_KEY = ("/health",)


def event(verdict: str, reason: str) -> dict:
    return {
        "id": "evt_mock_0001",
        "event_id": "evt_mock_0001",
        "environment_id": "env_ci_mock",
        "signal": verdict,
        "verdict": verdict,
        "reason": reason,
        "decision": {"verdict": verdict, "reason": reason},
    }


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server_version = "argos-mock/1.0"

    # ── plumbing ────────────────────────────────────────────────────────
    def log_message(self, fmt, *args):  # noqa: D401 - quiet-ish request log
        sys.stdout.write("[mock-argos] %s %s\n" % (self.command, self.path))
        sys.stdout.flush()

    def _send(self, status: int, payload) -> None:
        body = json.dumps(payload).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _read_body(self) -> str:
        length = int(self.headers.get("Content-Length") or 0)
        if length <= 0:
            return ""
        return self.rfile.read(length).decode("utf-8", errors="replace")

    def _path(self) -> str:
        return urlparse(self.path).path.rstrip("/") or "/"

    def _authorized(self) -> bool:
        path = self._path()
        if path in EXCLUDED_FROM_API_KEY:
            return True
        return bool((self.headers.get("X-API-Key") or "").strip())

    # ── verbs ───────────────────────────────────────────────────────────
    def do_GET(self):  # noqa: N802 - BaseHTTPRequestHandler API
        path = self._path()

        if path == "/health":
            self._send(200, {"ok": True, "service": "mock-argos"})
            return

        if not self._authorized():
            self._send(401, {"error": "missing_api_key"})
            return

        if path == "/api/v1/me":
            self._send(200, {"environment_id": "env_ci_mock", "org_id": "org_ci_mock"})
        elif path == "/api/v1/spec":
            self._send(200, {"spec": SPEC})
        elif path == "/api/v1/admin/blocklist/ip/check":
            self._send(200, {"blocked": False, "reason": None})
        elif path == "/api/v1/admin/blocklist/user/check":
            self._send(200, {"blocked": False, "reason": None})
        elif path == "/api/v1/admin/blocklist":
            self._send(200, {"entries": []})
        elif path.startswith("/api/v1/decisions/"):
            self._send(200, event("ALLOW", "Mock: no threat detected"))
        else:
            self._send(404, {"error": "not_found", "path": path})

    def do_POST(self):  # noqa: N802 - BaseHTTPRequestHandler API
        path = self._path()
        # Drain the body first so keep-alive connections stay in sync even
        # when we reject the request for a missing key.
        raw = self._read_body()

        if not self._authorized():
            self._send(401, {"error": "missing_api_key"})
            return

        if path == "/api/v1/ingest":
            if is_hostile(raw):
                self._send(403, event("BLOCK", "Mock: XSS payload detected"))
            else:
                self._send(200, event("ALLOW", "Mock: no threat detected"))
        elif path == "/api/v1/ingest/batch":
            self._send(200, {"events": []})
        elif path == "/api/v1/admin/blocklist":
            self._send(200, {"id": "blk_mock_0001", "blocked": True, "reason": "mock"})
        else:
            self._send(404, {"error": "not_found", "path": path})

    def do_DELETE(self):  # noqa: N802 - BaseHTTPRequestHandler API
        if not self._authorized():
            self._send(401, {"error": "missing_api_key"})
            return
        self._send(200, {"ok": True})


def main() -> int:
    port = int(sys.argv[1] if len(sys.argv) > 1 else os.environ.get("MOCK_PORT", "18700"))
    server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    print(f"[mock-argos] listening on http://127.0.0.1:{port}", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
