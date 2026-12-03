"""Synchronous stdio client for tests that also drive the interactive Windows desktop."""
from contextlib import contextmanager
import json
from queue import Empty, Queue
import subprocess
from threading import Thread


class McpClient:
    def __init__(self, process):
        self.process = process
        self.replies = Queue()
        self.sequence = 0
        Thread(target=self._read, daemon=True).start()

    def _read(self):
        try:
            for line in self.process.stdout:
                self.replies.put(line)
        finally:
            self.replies.put(None)

    def _send(self, method, **fields):
        message = dict(jsonrpc="2.0", method=method, **fields)
        try:
            self.process.stdin.write(json.dumps(message) + "\n")
            self.process.stdin.flush()
        except OSError as error:
            raise ConnectionError("AvaAvaDance MCP closed its input") from error

    def request(self, method, **params):
        self.sequence += 1
        self._send(method, id=self.sequence, params=params)
        try:
            line = self.replies.get(timeout=70)
        except Empty as error:
            raise TimeoutError(f"No MCP reply to {method}") from error
        if line is None:
            raise ConnectionError(f"AvaAvaDance MCP exited during {method}")
        reply = json.loads(line)
        assert reply["id"] == self.sequence, reply
        if "error" in reply:
            raise RuntimeError(reply["error"])
        return reply["result"]

    def initialize(self):
        response = self.request("initialize", protocolVersion="2025-11-25", capabilities={},
                                clientInfo={"name": "AvaAvaDance desktop verification", "version": "1"})
        assert response["serverInfo"]["name"] == "AvaAvaDance", response
        self._send("notifications/initialized")

    def call(self, tool, **arguments):
        result = self.request("tools/call", name="ava_" + tool, arguments=arguments)
        content = result["content"][0]
        if result.get("isError"):
            raise RuntimeError(content["text"])
        return content["data"] if content["type"] == "image" else json.loads(content["text"])


@contextmanager
def connect_mcp(application):
    with subprocess.Popen([str(application), "--mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          encoding="utf-8") as process:
        try:
            client = McpClient(process)
            client.initialize()
            yield client
        finally:
            try:
                process.stdin.close()
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=5)
