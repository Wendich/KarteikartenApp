import os
from pathlib import Path
import shutil
import signal
import subprocess
import tempfile
import time
import unittest

ROOT = Path(__file__).resolve().parents[1]


class StartskripteTest(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix="blueprinthub start test ")
        self.temp = Path(self.directory.name)
        self.project = self.temp / "Projekt"
        self.project.mkdir()
        (self.project / "Karteikarten WebApp").mkdir()
        for script in ("start-kartei-app.sh", "start-und-oeffnen.sh", "start-produktion.sh"):
            shutil.copy2(ROOT / script, self.project / script)
        commands = {
            "systemctl": """#!/bin/bash
printf 'systemctl %s\\n' "$*" >> "$TEST_LOG"
[ "$*" = "is-active --quiet caddy.service" ] && [ "$TEST_CADDY" = 1 ]
""",
            "curl": """#!/bin/bash
case "$*" in
    *https://blueprinthub.org/*) [ "$TEST_DOMAIN" = 1 ];;
    *) [ -f "$TEST_READY_FILE" ] && [ "$TEST_READY" = 1 ];;
esac
""",
            "pgrep": """#!/bin/bash
if [ "$TEST_DETECTION_ERROR" = 1 ]; then exit 3; fi
[ "$TEST_FIREFOX" = 1 ]
""",
            "firefox": """#!/bin/bash
printf 'firefox %s\\n' "$*" >> "$TEST_LOG"
""",
            "sleep": """#!/bin/bash
if [ "$1" = 3h ]; then
    printf 'sleep-pid %s\\n' "$$" >> "$TEST_LOG"
    exec /bin/sleep 10800
fi
/bin/sleep 0.01
""",
            "sudo": "#!/bin/bash\nprintf 'UNEXPECTED SUDO\\n' >> \"$TEST_LOG\"\nexit 99\n",
            "dotnet": """#!/usr/bin/python3
import os, signal, sys, time
from pathlib import Path
with open(os.environ['TEST_LOG'], 'a') as log:
    log.write('dotnet ' + ' '.join(sys.argv[1:]) + '\\n')
if sys.argv[1] == 'build':
    sys.exit(2 if os.environ['TEST_BUILD_ERROR'] == '1' else 0)
ready = Path(os.environ['TEST_READY_FILE'])
with open(os.environ['TEST_LOG'], 'a') as log:
    log.write('app-pid ' + str(os.getpid()) + '\\n')
def stop(*args):
    ready.unlink(missing_ok=True)
    with open(os.environ['TEST_LOG'], 'a') as log:
        log.write('app-stopped\\n')
    sys.exit(0)
signal.signal(signal.SIGTERM, stop)
ready.touch()
while True:
    time.sleep(0.05)
""",
        }
        for name, source in commands.items():
            command = self.temp / name
            command.write_text(source)
            command.chmod(0o700)
        backup = self.project / "backup-usb.sh"
        backup.write_text('#!/bin/bash\nprintf "backup %s\\n" "$*" >> "$TEST_LOG"\n')
        self.env = {
            **os.environ, "PATH": str(self.temp) + ":" + os.environ["PATH"],
            "XDG_RUNTIME_DIR": str(self.temp), "TEST_LOG": str(self.temp / "calls"),
            "TEST_READY_FILE": str(self.temp / "ready"),
            "TEST_FIREFOX": "1", "TEST_CADDY": "1", "TEST_DOMAIN": "1",
            "TEST_READY": "1", "TEST_DETECTION_ERROR": "0", "TEST_BUILD_ERROR": "0",
            # Ohne ausgelieferte Version baut das Startskript wie bisher selbst.
            "BLUEPRINTHUB_VERSIONEN": str(self.temp / "versionen"),
        }
        self.processes = []
        self.outputs = []

    def tearDown(self):
        for process in self.processes:
            if process.poll() is None:
                os.killpg(process.pid, signal.SIGTERM)
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    os.killpg(process.pid, signal.SIGKILL)
                    process.wait(timeout=5)
        for output in self.outputs:
            output.close()
        self.directory.cleanup()

    def start(self, script="start-kartei-app.sh", **env):
        path = self.temp / f"output-{len(self.processes)}"
        output = path.open("w")
        self.outputs.append(output)
        process = subprocess.Popen(
            ["bash", str(self.project / script)], env={**self.env, **env},
            stdin=subprocess.DEVNULL, stdout=output, stderr=subprocess.STDOUT,
            start_new_session=True,
        )
        self.processes.append(process)
        return process, path

    def wait_text(self, path, text):
        deadline = time.monotonic() + 5
        while time.monotonic() < deadline:
            content = path.read_text()
            if text in content:
                return content
            time.sleep(0.01)
        self.fail(f"{text!r} fehlt in {path.read_text()!r}; Log: {self.calls()}")

    def calls(self):
        path = self.temp / "calls"
        return path.read_text() if path.exists() else ""

    def stop(self, process):
        os.killpg(process.pid, signal.SIGINT)
        self.assertEqual(process.wait(timeout=5), 130)
        self.assertIn("app-stopped", self.calls())
        self.assertFalse((self.temp / "ready").exists())
        for line in self.calls().splitlines():
            if line.startswith(("app-pid ", "sleep-pid ")):
                pid = int(line.split()[1])
                state = Path(f"/proc/{pid}/stat")
                # Die Kinder schlafen drei Stunden; wer nach dieser Frist noch
                # läuft, ist ein echtes Leck und kein verzögertes Beenden.
                deadline = time.monotonic() + 5
                while time.monotonic() < deadline:
                    if not state.exists() or state.read_text().split(") ", 1)[1][0] == "Z":
                        break
                    time.sleep(0.01)
                self.assertTrue(not state.exists() or state.read_text().split(") ", 1)[1][0] == "Z",
                                f"Kindprozess {pid} läuft nach Strg+C weiter.")

    def test_terminal_owns_app_and_ctrl_c_stops_app_and_backup_sleep(self):
        process, output = self.start()
        self.wait_text(output, "vorhandenen Tab")
        deadline = time.monotonic() + 5
        while "sleep-pid " not in self.calls() and time.monotonic() < deadline:
            time.sleep(0.01)
        self.assertIsNone(process.poll())
        self.assertIn("Strg+C", output.read_text())
        self.assertIn("backup --voll", self.calls())
        self.assertNotIn("--user", self.calls())
        self.assertNotIn("firefox ", self.calls())
        self.stop(process)

    def test_old_shortcut_uses_same_terminal_start(self):
        process, output = self.start(script="start-und-oeffnen.sh")
        self.wait_text(output, "vorhandenen Tab")
        self.assertNotIn("--user", self.calls())
        self.stop(process)

    def test_only_closed_firefox_opens_public_address(self):
        process, output = self.start(TEST_FIREFOX="0")
        deadline = time.monotonic() + 5
        while "firefox " not in self.calls() and time.monotonic() < deadline:
            time.sleep(0.01)
        self.assertIn("firefox https://blueprinthub.org/", self.calls())
        self.assertNotIn("--new-tab", self.calls())
        self.assertNotIn("--new-window", self.calls())
        self.stop(process)

    def test_second_terminal_does_not_stop_or_duplicate_app(self):
        first, output = self.start()
        self.wait_text(output, "vorhandenen Tab")
        second, second_output = self.start()
        self.assertNotEqual(second.wait(timeout=5), 0)
        self.assertIn("läuft bereits", second_output.read_text())
        self.assertEqual(self.calls().count("app-pid "), 1)
        self.assertIsNone(first.poll())
        self.stop(first)
        restarted, restarted_output = self.start()
        self.wait_text(restarted_output, "vorhandenen Tab")
        self.stop(restarted)

    def test_existing_port_is_not_taken_over(self):
        (self.temp / "ready").touch()
        process, output = self.start()
        self.assertNotEqual(process.wait(timeout=5), 0)
        self.assertIn("Port 5000 ist bereits belegt", output.read_text())
        self.assertNotIn("app-pid", self.calls())

    def test_caddy_failure_is_visible_before_app_start(self):
        process, output = self.start(TEST_CADDY="0")
        self.assertNotEqual(process.wait(timeout=5), 0)
        self.assertIn("sudo systemctl start caddy", output.read_text())
        self.assertNotIn("dotnet ", self.calls())
        self.assertNotIn("UNEXPECTED SUDO", self.calls())

    def test_delivered_version_starts_without_rebuild(self):
        version = self.temp / "versionen" / "versionen" / "20261129-120000-abc1234"
        version.mkdir(parents=True)
        (version / "Karteikarten WebApp.dll").write_text("")
        (self.temp / "versionen" / "aktuell").symlink_to(version)
        process, output = self.start(TEST_BUILD_ERROR="1")
        self.wait_text(output, "Starte ausgelieferte Version 20261129-120000-abc1234")
        deadline = time.monotonic() + 5
        while "app-pid" not in self.calls() and time.monotonic() < deadline:
            time.sleep(0.01)
        self.assertNotIn("dotnet build", self.calls())
        self.assertIn(f"dotnet {version}/Karteikarten WebApp.dll", self.calls())
        self.stop(process)

    def test_failed_build_never_starts_app_or_backup(self):
        process, output = self.start(TEST_BUILD_ERROR="1")
        self.assertNotEqual(process.wait(timeout=5), 0)
        self.assertNotIn("app-pid", self.calls())
        self.assertNotIn("backup --voll", self.calls())

    def test_domain_failure_leaves_app_visible_and_never_opens_localhost(self):
        process, output = self.start(TEST_DOMAIN="0", TEST_FIREFOX="0")
        self.wait_text(output, "ist noch nicht erreichbar")
        self.assertIsNone(process.poll())
        self.assertNotIn("firefox ", self.calls())
        self.stop(process)

    def test_process_detection_failure_never_opens_extra_tab(self):
        process, output = self.start(TEST_DETECTION_ERROR="1")
        self.wait_text(output, "Prozessprüfung fehlgeschlagen")
        self.assertNotIn("firefox ", self.calls())
        self.stop(process)

    def test_unready_app_is_reported_in_terminal(self):
        process, output = self.start(TEST_READY="0")
        self.wait_text(output, "nicht rechtzeitig bereit")
        self.assertNotIn("firefox ", self.calls())
        self.stop(process)


if __name__ == "__main__":
    unittest.main()
