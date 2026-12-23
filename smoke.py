"""Run against a disposable Compose project with RATE=1 BURST=8 and demo keys."""
import concurrent.futures
import json
import subprocess
import time
import urllib.error
import urllib.request

CLIENT = "demo-client-key-12345"
ADMIN = "demo-operator-key-12345"
ROUTES = "/_admin/routes"


def call(port=8080, path="/api/items?q=1", key=CLIENT, data=None, expected=200):
    req = urllib.request.Request(f"http://127.0.0.1:{port}{path}",
                                 headers={"Authorization": "Bearer " + key})
    if data is not None:
        req.method = "PUT"
        req.add_header("Content-Type", "application/json")
        req.data = json.dumps(data).encode()
    try:
        response = urllib.request.urlopen(req, timeout=6)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        body = response.read().decode()
        assert response.status == expected, (path, response.status, body)
        return body


def eventually(check):
    for _ in range(40):
        try:
            if check():
                return
        except (OSError, AssertionError):
            pass
        time.sleep(0.5)
    raise RuntimeError("Timed out", check())


def compose(*args):
    subprocess.run(["docker", "compose", *args], check=True)


for node in [8080, 8081]:
    eventually(lambda: call(node, "/_live") == "")
call(key="invalid", expected=401)
call(path=ROUTES, expected=403)
call(key=ADMIN, expected=403)
snapshot = json.loads(call(8080, ROUTES, ADMIN))
eventually(lambda: json.loads(call(8081, ROUTES, ADMIN)) == snapshot)
snapshot["rules"] = [{"prefix": "/api", "policy": "least-active",
                      "origins": ["http://blue", "http://green"]}]
with concurrent.futures.ThreadPoolExecutor(2) as executor:
    def publish(port):
        try:
            return json.loads(call(port, ROUTES, ADMIN, snapshot))["version"]
        except AssertionError as error:
            assert error.args[0][1] == 409
            return None
    results = list(executor.map(publish, [8080, 8081]))
    assert results.count(None) == 1
for node in [8080, 8081]:
    eventually(lambda: json.loads(call(node, ROUTES, ADMIN))["version"] == snapshot["version"] + 1)
print("roles and competing route updates passed")
assert {call(), call()} == {"blue GET /api/items?q=1", "green GET /api/items?q=1"}
call(path="/apix", expected=404)
for _ in range(5):
    call(8081)
call(expected=429)
assert "gatekeeper_limited_total" in call(8080, "/_admin/metrics", ADMIN)
print("routing, header stripping and shared quota passed")
try:
    compose("stop", "blue")
    time.sleep(6)
    assert all(call().startswith("green ") for _ in range(3))
    compose("stop", "redis")
    call(expected=503)
finally:
    compose("start", "blue", "redis")
eventually(lambda: call().startswith("blue "))
print("isolation, Redis outage and recovery passed")
