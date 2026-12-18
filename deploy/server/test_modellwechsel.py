import contextlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch
import urllib.error
import urllib.request

import modellwechsel as manager
import modellzugang as proxy


def container(name="122b", legacy=False):
    model = manager.ALL[name]
    args = ["-m", model["path"], "--alias", model["id"], "-ngl", model["ngl"],
            "-ncmoe", model["ncmoe"], "-t", model.get("faeden", manager.FAEDEN_STANDARD),
            "-c", manager.ctx(name), "-np", "1",
            "-b", "512", "-ub", "128", "-fa", "off", "--no-mmproj",
            "--load-mode", model.get("ladeart", manager.LADEART_STANDARD)]
    if not model.get("umordnen", manager.UMORDNEN_STANDARD):
        args.append("--no-repack")
    args += ["--jinja", "--api-key-file", "/secrets/api-key",
            "--host", "0.0.0.0" if legacy else "127.0.0.1",
            "--port", "8080" if legacy else "8081"]
    if legacy and name == "122b":
        args[args.index("--alias") + 1] += "," + manager.ALL["35b"]["id"]
    return {"Image": manager.IMAGE, "Path": "llama-server", "Args": args,
            "Config": {"Env": ["LLAMA_CACHE=/models", "HSA_OVERRIDE_GFX_VERSION=9.0.6"]},
            "State": {"Status": "running", "OOMKilled": False, "Restarting": False},
            "HostConfig": {"NetworkMode": "host", "IpcMode": "host",
                           "CpusetCpus": model.get("cpus", manager.KERNE_STANDARD),
                           "CpusetMems": model["mems"], "ShmSize": 8589934592, "Privileged": False,
                           "Memory": 0, "CapAdd": None, "DeviceRequests": None,
                           "SecurityOpt": ["label=disable"], "GroupAdd": ["video"],
                           "Devices": [{"PathOnHost": p, "PathInContainer": p,
                                        "CgroupPermissions": "rwm"} for p in ["/dev/kfd", "/dev/dri"]],
                           "RestartPolicy": {"Name": "always"}},
            "Mounts": [{"Type": "bind", "Source": source, "Destination": target, "RW": rw}
                       for source, target, rw in [
                           ("/srv/models", "/models", True), ("/srv/llama", "/secrets", False),
                           (str(Path.home() / "rocblas-633/library"),
                            "/opt/rocm/lib/rocblas/library", False)]]}


class ManagerTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(dir=Path(__file__).parent)
        self.addCleanup(self.directory.cleanup)
        root = Path(self.directory.name)
        self.paths = patch.object(manager, "STATE", root)
        self.paths.start()
        self.addCleanup(self.paths.stop)

    def test_exact_ids_and_runtime_settings(self):
        for name in manager.MODELS:
            self.assertEqual(manager.validate(container(name)), name)
        self.assertEqual(manager.validate(container(legacy=True), legacy=True), "122b")
        with self.assertRaises(manager.Refused):
            manager.validate(container(legacy=True))

    def test_unknown_changes_refused(self):
        alterations = [
            ("HostConfig", "CpusetMems", "1"), ("HostConfig", "CpusetCpus", "0-47"),
            ("HostConfig", "Privileged", True), ("Image", None, "other"),
        ]
        for section, key, value in alterations:
            c = container()
            if key is None:
                c[section] = value
            else:
                c[section][key] = value
            with self.subTest(section=section, key=key), self.assertRaises(manager.Refused):
                manager.validate(c)
        for flag, value in [("-np", "2"), ("-c", "8192"), ("--alias", manager.ALL["35b"]["id"])]:
            c = container()
            c["Args"][c["Args"].index(flag) + 1] = value
            with self.subTest(flag=flag), self.assertRaises(manager.Refused):
                manager.validate(c)
        c = container()
        c["Mounts"].pop()
        with self.assertRaises(manager.Refused):
            manager.validate(c)

    def test_busy_unknown_and_empty_slots_refused(self):
        for slots in [[], [{"is_processing": True}], [{}], [{"is_processing": 0}],
                      [{"is_processing": False}, {"is_processing": False}]]:
            with patch.object(manager, "api", side_effect=[{"status": "ok"}, slots]):
                with self.subTest(slots=slots), self.assertRaises(manager.Refused):
                    manager.idle(8081)
        with patch.object(manager, "api", side_effect=[{"status": "ok"}, [{"is_processing": False}]]):
            manager.idle(8081)

    def test_busy_shared_lock_refuses_switch_before_docker(self):
        with manager.admission_lock(False):
            with patch.object(manager, "credentials", return_value="private"), \
                 patch.object(manager, "inspect") as inspect:
                with self.assertRaises(manager.Refused):
                    manager.switch("qwen35b")
                inspect.assert_not_called()

    @contextlib.contextmanager
    def external_intake_lock(self, offset=0):
        process = subprocess.Popen(
            [sys.executable, "-c",
             "import fcntl,sys;"
             "f=open(sys.argv[1],'a+b');"
             "fcntl.lockf(f.fileno(),fcntl.LOCK_EX|fcntl.LOCK_NB,1,int(sys.argv[2]));"
             "print('locked',flush=True);sys.stdin.read(1)",
             str(manager.STATE / "intake.lock"), str(offset)],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            self.assertEqual(process.stdout.readline().strip(), "locked")
            yield
        finally:
            process.communicate(input="x", timeout=10)
            self.assertEqual(process.returncode, 0)

    def test_busy_posix_intake_lock_refuses_switch_without_changing_ready_state(self):
        manager.write_state("bereit", aktiv="122b", model_id=manager.ALL["122b"]["id"])
        before = (manager.STATE / "wechsel.json").read_bytes()
        with self.external_intake_lock(), \
             patch.object(manager, "credentials", return_value="private"), \
             patch.object(manager, "inspect") as inspect:
            with self.assertRaisesRegex(manager.Refused, "Intake-Lock belegt"):
                manager.switch("qwen35b")
            inspect.assert_not_called()
            self.assertEqual((manager.STATE / "wechsel.json").read_bytes(), before)

    def test_posix_intake_lock_covers_only_byte_zero_and_releases(self):
        with self.external_intake_lock(offset=1):
            with manager.intake_lock():
                pass
        with manager.intake_lock():
            process = subprocess.run(
                [sys.executable, "-c",
                 "import fcntl,sys;"
                 "f=open(sys.argv[1],'a+b');"
                 "fcntl.lockf(f.fileno(),fcntl.LOCK_EX|fcntl.LOCK_NB,1,0)",
                 str(manager.STATE / "intake.lock")],
                capture_output=True, text=True)
            self.assertNotEqual(process.returncode, 0)
        with self.external_intake_lock():
            pass

    def test_models_metadata_must_match_real_gguf(self):
        data = {"data": [{"id": manager.ALL["122b"]["id"],
                          "meta": {"n_params": 122111526912, "n_ctx": 16384}}]}
        with patch.object(manager, "api", return_value=data):
            self.assertEqual(manager.verify_models("122b")["n_params"], 122111526912)
        for bad in [{"data": []}, {"data": [data["data"][0], data["data"][0]]},
                    {"data": [{"id": manager.ALL["35b"]["id"], "meta": data["data"][0]["meta"]}]}]:
            with patch.object(manager, "api", return_value=bad), self.assertRaises(manager.Refused):
                manager.verify_models("122b")
        data["data"][0]["meta"]["n_params"] = 35000000000
        with patch.object(manager, "api", return_value=data), self.assertRaises(manager.Refused):
            manager.verify_models("122b")

    def test_short_completion_requires_right_returned_model(self):
        result = {"model": manager.MODELS["gptoss120b"]["id"],
                  "choices": [{"message": {"content": "OK"}}]}
        with patch.object(manager, "api", return_value=result) as aufruf:
            self.assertEqual(manager.completion("gptoss120b"), "OK")
        anfrage = aufruf.call_args.args[1]
        self.assertEqual(anfrage["chat_template_kwargs"], {"reasoning_effort": "low"})
        self.assertGreaterEqual(anfrage["max_tokens"], 200)
        result["model"] = manager.MODELS["qwen35b"]["id"]
        with patch.object(manager, "api", return_value=result), self.assertRaises(manager.Refused):
            manager.completion("gptoss120b")

    def test_three_models_one_standard_and_retired_not_selectable(self):
        self.assertEqual(set(manager.MODELS), {"qwen35b", "devstral24b", "gptoss120b", "gemma26b",
                                               "qwen235b", "kimi1t", "qwen38"})
        self.assertIn(manager.STANDARD, manager.MODELS)
        self.assertFalse(set(manager.RETIRED) & set(manager.MODELS))
        for name in manager.ALL:
            self.assertEqual(manager.validate(container(name)), name)
        with patch.object(manager, "command") as run:
            manager.create("devstral24b")
        args = run.call_args.args
        self.assertEqual(args[args.index("-ngl") + 1], manager.MODELS["devstral24b"]["ngl"])
        self.assertEqual(manager.validate(container("devstral24b")), "devstral24b")

    def test_context_size_per_model(self):
        self.assertEqual(manager.ctx("devstral24b"), "262144")
        self.assertEqual(manager.ctx("qwen35b"), "262144")
        with patch.object(manager, "command") as run:
            manager.create("devstral24b")
        args = run.call_args.args
        self.assertEqual(args[args.index("-c") + 1], "262144")
        falsch = container("devstral24b")
        falsch["Args"][falsch["Args"].index("-c") + 1] = "16384"
        with self.assertRaises(manager.Refused):
            manager.validate(falsch)
        meta = {"data": [{"id": manager.MODELS["devstral24b"]["id"],
                          "meta": {"n_params": 23572403200, "n_ctx": 16384}}]}
        with patch.object(manager, "api", return_value=meta), self.assertRaises(manager.Refused):
            manager.verify_models("devstral24b")
        meta["data"][0]["meta"]["n_ctx"] = 262144
        with patch.object(manager, "api", return_value=meta):
            self.assertEqual(manager.verify_models("devstral24b")["n_ctx"], 262144)

    def test_running_model_with_previous_settings_is_accepted_only_as_source(self):
        alt = container("devstral24b")
        args = alt["Args"]
        args[args.index("-ngl") + 1] = "32"
        args[args.index("-c") + 1] = "16384"
        # Der zugehoerige "frueher"-Eintrag stammt aus der Zeit vor dem 15.12.2026, als die
        # Modelle noch mems "1" hatten. Ein Container mit diesen alten ngl/ctx-Werten hat
        # also auch die alte RAM-Bindung - die Mischung aus altem ngl und heutigem mems hat
        # es nie gegeben, und die Pruefung lehnt sie zu Recht ab.
        alt["HostConfig"]["CpusetMems"] = "1"
        self.assertEqual(manager.validate(alt, laufend=True), "devstral24b")
        with self.assertRaises(manager.Refused):
            manager.validate(alt)
        meta = {"data": [{"id": manager.MODELS["devstral24b"]["id"],
                          "meta": {"n_params": 23572403200, "n_ctx": 16384}}]}
        with patch.object(manager, "api", return_value=meta):
            self.assertEqual(manager.verify_models("devstral24b", laufend=True)["n_ctx"], 16384)
        fremd = container("devstral24b")
        fremd["Args"][fremd["Args"].index("-ngl") + 1] = "40"
        with self.assertRaises(manager.Refused):
            manager.validate(fremd, laufend=True)

    def test_ram_knoten_muss_zum_modelleintrag_passen(self):
        # Bis zum 15.12.2026 war NUMA 0 fuer die Website reserviert und jedes Modell musste
        # mems "1" haben. Auf Wunsch des Betreibers duerfen seitdem alle Modelle den Speicher
        # beider Prozessoren benutzen (Commit b34d535): Linux belegt ohnehin zuerst den
        # eigenen Knoten, und die sehr grossen Modelle passen sonst nirgends hin. Dieser Test
        # prueft deshalb nicht mehr einen festen Wert, sondern das, was weiterhin gilt: Der
        # Container muss genau die Bindung des Modelleintrags haben, und jede Abweichung wird
        # abgelehnt - auch eine engere.
        for name in manager.MODELS:
            self.assertEqual(manager.MODELS[name]["mems"], "0,1")
        for name in ("qwen35b", "gptoss120b"):
            for abweichend in ("0", "1"):
                falsch = container(name)
                falsch["HostConfig"]["CpusetMems"] = abweichend
                with self.assertRaises(manager.Refused):
                    manager.validate(falsch)

    def test_gptoss_frueherer_lauf_nur_fuer_neustart_erlaubt(self):
        alt = container("gptoss120b")
        alt["Args"][alt["Args"].index("-c") + 1] = "16384"
        alt["Args"][alt["Args"].index("-ncmoe") + 1] = "30"
        alt["HostConfig"]["CpusetMems"] = "0,1"
        self.assertEqual(manager.validate(alt, laufend=True), "gptoss120b")
        with self.assertRaises(manager.Refused):
            manager.validate(alt)
        gemischt = container("gptoss120b")
        gemischt["Args"][gemischt["Args"].index("-ncmoe") + 1] = "30"
        with self.assertRaises(manager.Refused):
            manager.validate(gemischt, laufend=True)

    def test_proxy_readiness_waits_until_socket_is_bound(self):
        with patch.object(manager, "api", side_effect=[
            urllib.error.URLError("not listening"),
            {"status": "ok"},
            {"data": [{"id": manager.ALL["122b"]["id"],
                       "meta": {"n_params": 122111526912, "n_ctx": 16384}}]},
        ]), patch.object(manager.time, "sleep"):
            self.assertEqual(manager.ready_proxy("122b")["n_params"], 122111526912)

    def test_create_is_explicit_and_keeps_all_required_bindings(self):
        with patch.object(manager, "command") as run:
            manager.create("qwen35b")
        args = run.call_args.args
        self.assertEqual(args[args.index("--alias") + 1], manager.MODELS["qwen35b"]["id"])
        self.assertEqual(args[args.index("-m") + 1], manager.MODELS["qwen35b"]["path"])
        self.assertIn(str(Path.home() / "rocblas-633/library") + ":/opt/rocm/lib/rocblas/library:ro", args)
        self.assertIn("/srv/llama:/secrets:ro", args)
        self.assertNotIn("-hf", args)
        self.assertNotIn("--api-key", args)
        self.assertEqual(args[args.index("--cpuset-mems") + 1], "0,1")

    def test_switch_stops_one_model_before_starting_next(self):
        calls = []

        def checked_completion(name):
            process = subprocess.run(
                [sys.executable, "-c",
                 "import fcntl,sys;"
                 "f=open(sys.argv[1],'a+b');"
                 "fcntl.lockf(f.fileno(),fcntl.LOCK_EX|fcntl.LOCK_NB,1,0)",
                 str(manager.STATE / "intake.lock")],
                capture_output=True, text=True)
            self.assertNotEqual(process.returncode, 0)
            return "OK"

        with patch.object(manager, "credentials", return_value="private"), \
             patch.object(manager, "inspect", side_effect=[container(), container("qwen35b")]), \
             patch.object(manager, "validate_files"), patch.object(manager, "idle"), \
             patch.object(manager, "verify_models"), \
             patch.object(manager, "ready", return_value={"n_params": 35000000000}), \
             patch.object(manager, "ready_proxy", return_value={}), \
             patch.object(manager, "completion", side_effect=checked_completion), \
             patch.object(manager, "service_active", return_value=True), \
             patch.object(manager, "command", side_effect=lambda *a: calls.append(a) or ""):
            result = manager.switch("qwen35b")
        self.assertEqual(result["aktiv"], "qwen35b")
        stop = next(i for i, c in enumerate(calls) if c[:2] == ("docker", "stop"))
        start = next(i for i, c in enumerate(calls) if c[:2] == ("docker", "start"))
        self.assertLess(stop, start)
        self.assertEqual(json.loads((manager.STATE / "wechsel.json").read_text())["phase"], "bereit")

    def test_failed_inference_restores_previous_container_without_two_running(self):
        calls = []
        stopped = container("qwen35b")
        stopped["State"]["Status"] = "exited"
        with patch.object(manager, "credentials", return_value="private"), \
             patch.object(manager, "inspect", side_effect=[container(), container("qwen35b"), stopped]), \
             patch.object(manager, "validate_files"), patch.object(manager, "idle"), \
             patch.object(manager, "verify_models"), patch.object(manager, "ready", return_value={}), \
             patch.object(manager, "ready_proxy", return_value={}), \
             patch.object(manager, "completion", side_effect=manager.Refused("test")), \
             patch.object(manager, "service_active", return_value=True), \
             patch.object(manager, "command", side_effect=lambda *a: calls.append(a) or ""):
            with self.assertRaises(manager.Refused):
                manager.switch("qwen35b")
        self.assertEqual(sum(c[:2] == ("docker", "stop") for c in calls), 2)
        self.assertEqual(json.loads((manager.STATE / "wechsel.json").read_text())["phase"], "fehlgeschlagen")


class ProxyTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(dir=Path(__file__).parent)
        self.addCleanup(self.directory.cleanup)
        root = Path(self.directory.name)
        self.paths = patch.multiple(manager, STATE=root)
        self.paths.start()
        self.addCleanup(self.paths.stop)
        self.proxy_paths = patch.object(proxy, "STATE", root)
        self.proxy_paths.start()
        self.addCleanup(self.proxy_paths.stop)
        manager.write_state("bereit", model_id=manager.ALL["122b"]["id"])
        self.key = "test-key-local-not-an-external-key"
        self.credentials = patch.object(proxy, "credentials", return_value=self.key)
        self.credentials.start()
        self.addCleanup(self.credentials.stop)
        self.backend_calls = []

        def backend(handler, path, body, key):
            self.backend_calls.append((path, body))
            handler.error(200, "OK")

        self.backend = patch.object(proxy.Handler, "backend", new=backend)
        self.backend.start()
        self.addCleanup(self.backend.stop)
        self.server = proxy.Server(("127.0.0.1", 0), proxy.Handler)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.addCleanup(self.server.server_close)
        self.addCleanup(self.server.shutdown)
        self.base = f"http://127.0.0.1:{self.server.server_port}"

    def request(self, model=None, path="/v1/chat/completions", key=None):
        body = json.dumps({"model": model, "messages": []}).encode() if model else None
        request = urllib.request.Request(self.base + path, data=body,
                                         headers={"Authorization": "Bearer " + (key or self.key)})
        try:
            with urllib.request.urlopen(request, timeout=5) as response:
                return response.status
        except urllib.error.HTTPError as error:
            code = error.code
            error.close()
            return code

    def test_wrong_model_never_reaches_backend(self):
        self.assertEqual(self.request(manager.ALL["35b"]["id"]), 404)
        self.assertFalse(self.backend_calls)
        self.assertEqual(self.request(manager.ALL["122b"]["id"]), 200)
        self.assertEqual(len(self.backend_calls), 1)

    def test_switch_lock_and_crashed_switch_fail_closed(self):
        with manager.admission_lock(True):
            self.assertEqual(self.request(manager.ALL["122b"]["id"]), 503)
            self.assertEqual(self.request(path="/slots"), 200)
        manager.write_state("wechsel")
        self.assertEqual(self.request(manager.ALL["122b"]["id"]), 503)

    def test_both_ready_contract_phases_are_accepted(self):
        for phase in ["bereit", "erfolgreich"]:
            manager.write_state(phase, model_id=manager.ALL["122b"]["id"])
            self.assertEqual(self.request(manager.ALL["122b"]["id"]), 200)

    def test_authentication_and_no_admin_endpoints(self):
        self.assertEqual(self.request(manager.ALL["122b"]["id"], key="wrong"), 401)
        for path in ["/switch", "/docker", "/v1/models?x=1", "/slots/0"]:
            self.assertEqual(self.request(path=path), 404)
        self.assertFalse(self.backend_calls)


if __name__ == "__main__":
    unittest.main()
