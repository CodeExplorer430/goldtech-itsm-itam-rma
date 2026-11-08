#!/usr/bin/env python3
"""TEST DOUBLE for the model runtime (Ollama /api/chat). NOT a model and NOT evidence of model behaviour.

Binds to loopback only. Returns the source text with a final period added, which the backend fidelity guard accepts, so the
real API endpoint, authorization, versioning and persistence paths can be exercised deterministically. Marker words in the
source text select failure modes: SIMULATE-OUTAGE (HTTP 500), SIMULATE-GARBAGE (invalid JSON), SIMULATE-CLARIFY
(needs_clarification), SIMULATE-SLOW (delays past the API timeout). The request body is never logged.
"""
import argparse
import json
import time
from http.server import BaseHTTPRequestHandler, HTTPServer


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *_args):  # never log request content
        pass

    def read_body(self):
        if "chunked" in self.headers.get("Transfer-Encoding", "").lower():
            data = b""
            while True:
                size = int(self.rfile.readline().strip().split(b";")[0] or b"0", 16)
                if size == 0:
                    self.rfile.readline()
                    return data
                data += self.rfile.read(size)
                self.rfile.readline()
        return self.rfile.read(int(self.headers.get("Content-Length", "0")))

    def do_POST(self):
        try:
            body = json.loads(self.read_body() or b"{}")
            last = json.loads(body["messages"][-1]["content"])
            source = next((v for k, v in last.items() if k.lower() == "sourcetext"), "")
        except (ValueError, KeyError, IndexError, TypeError, AttributeError):
            self.send_error(400)
            return
        if "SIMULATE-OUTAGE" in source:
            self.send_error(500)
            return
        if "SIMULATE-SLOW" in source:
            time.sleep(35)
        if "SIMULATE-GARBAGE" in source:
            content = "not json"
        elif "SIMULATE-CLARIFY" in source:
            content = json.dumps({"status": "needs_clarification", "suggestion": ""})
        else:
            suggestion = source if source.rstrip().endswith((".", "!", "?")) else source.rstrip() + "."
            content = json.dumps({"status": "suggested", "suggestion": suggestion})
        payload = json.dumps({"message": {"role": "assistant", "content": content}}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=11435)
    args = parser.parse_args()
    HTTPServer(("127.0.0.1", args.port), Handler).serve_forever()
