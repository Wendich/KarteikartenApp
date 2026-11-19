import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import mining
import p2pool_runtime
from p2pool_runtime import primary_address
from wallet import keccak256, validate

VALID = "48edfHu7V9Z84YzzMa6fUueoELZ9ZRXq9VetWzYGzKt52XU5xvqgzYnDK9URnRoJMk1j8nLwEVsaSWJ4fhdUyZijBGUicoD"


class WalletTests(unittest.TestCase):
    def test_keccak_vectors(self):
        self.assertEqual(keccak256(b"").hex(),
            "c5d2460186f7233c927e7db2dcc703c0e500b653ca82273b7bfad8045d85a470")
        self.assertEqual(keccak256(b"abc").hex(),
            "4e03657aea45a94fc7d47ba826c8d667c0d1e6e33a64a036ec44f58fa12d6c45")

    def test_known_public_address(self):
        self.assertEqual(validate(VALID), VALID)

    def test_typo_checksum_rejected(self):
        with self.assertRaisesRegex(ValueError, "pruefsumme"):
            validate(VALID[:-1] + "E")

    def test_private_or_other_coin_input_rejected(self):
        for value in ["", "seed words secret", "0x" + "a" * 40, "a" * 95, "4" + "0" * 94]:
            with self.assertRaises(ValueError):
                validate(value)


class PolicyTests(unittest.TestCase):
    def setUp(self):
        self.policy = mining.Policy()

    def call(self, now=100, **kwargs):
        values = dict(busy=False, web_cpu=0, memory_gib=20, temperature=40)
        return self.policy.decide(now=now, **(values | kwargs))

    def test_idle_allows_mining(self):
        self.assertIsNone(self.call())

    def test_model_pauses_and_waits_30_seconds(self):
        self.assertEqual(self.call(busy=True), "KI-Anfrage aktiv")
        self.assertEqual(self.call(now=129.9), "Ruhezeit nach Last")
        self.assertIsNone(self.call(now=130))

    def test_idle_website_and_short_cpu_bursts_do_not_pause_mining(self):
        self.assertIsNone(self.call(web_cpu=0.15))
        self.assertIsNone(self.call(web_cpu=1.14))
        self.assertIsNone(self.call(now=100.5, web_cpu=4))
        self.assertIsNone(self.call(now=101.0, web_cpu=4))
        self.assertIsNone(self.call(now=101.5, web_cpu=1.14))

    def test_sustained_heavy_website_load_pauses_after_three_seconds(self):
        self.assertIsNone(self.call(web_cpu=3.999))
        self.assertIsNone(self.call(now=101, web_cpu=4))
        self.assertIsNone(self.call(now=103.9, web_cpu=4))
        self.assertEqual(self.call(now=104, web_cpu=4), "Website-/LibreChat-Last")
        self.assertEqual(self.call(now=105, web_cpu=0), "Ruhezeit nach Last")

    def test_website_load_must_be_continuous(self):
        self.assertIsNone(self.call(web_cpu=4))
        self.assertIsNone(self.call(now=102.9, web_cpu=4))
        self.assertIsNone(self.call(now=103, web_cpu=3.99))
        self.assertIsNone(self.call(now=104, web_cpu=4))

    def test_active_model_request_still_pauses_immediately(self):
        self.assertEqual(self.call(busy=True), "KI-Anfrage aktiv")

    def test_memory_threshold(self):
        self.assertIsNone(self.call(memory_gib=10))
        self.assertIn("RAM", self.call(memory_gib=9.99))

    def test_thermal_hysteresis(self):
        self.assertEqual(self.call(temperature=85), "CPU-Temperatur zu hoch")
        self.assertEqual(self.call(now=140, temperature=80), "CPU-Temperatur zu hoch")
        self.assertEqual(self.call(now=141, temperature=79), "Ruhezeit nach Last")
        self.assertIsNone(self.call(now=171, temperature=79))

    def test_monitor_error_fails_closed(self):
        self.assertIn("nicht verfuegbar", self.call(error="Modell nicht erreichbar"))


class ConfigTests(unittest.TestCase):
    def test_guard_does_not_start_test_clock_during_node_sync(self):
        self.run_pending_guard("Monero synchronisiert: 10/100", False)

    def test_guard_starts_test_clock_only_after_readiness(self):
        self.run_pending_guard(None, True)

    def run_pending_guard(self, readiness, should_start):
        class Stop:
            stopped = False
            def is_set(self): return self.stopped
            def wait(self, seconds): self.stopped = True
            def set(self): self.stopped = True
        class Policy:
            blocked_until = 0
            def decide(self, *args): return None
        data = {"wallet": VALID, "pool": mining.P2POOL, "control_token": "test",
                "stop_at": None, "start_requested": True}
        with patch.object(mining, "settings", return_value=data), \
             patch.object(mining.threading, "Event", return_value=Stop()), \
             patch.object(mining.signal, "signal"), \
             patch.object(mining, "Policy", return_value=Policy()), \
             patch.object(mining, "observe", return_value=(False, 0, 30, 40)), \
             patch.object(mining, "pool_readiness", return_value=readiness), \
             patch.object(mining, "Miner") as miner, \
             patch.object(mining, "update_status"), \
             patch.object(mining, "write_json") as write, \
             patch.object(mining.time, "time", return_value=100), \
             patch.object(mining, "log"):
            miner.return_value.process.poll.return_value = None
            mining.guard()
            if should_start:
                self.assertEqual(data["stop_at"], 100 + 72 * 3600)
                miner.assert_called_once()
                self.assertTrue(any(call.args[0] == mining.SETTINGS for call in write.call_args_list))
            else:
                self.assertIsNone(data["stop_at"])
                miner.assert_not_called()
                self.assertFalse(any(call.args[0] == mining.SETTINGS for call in write.call_args_list))

    def test_p2pool_uses_local_stratum_not_wallet_as_miner_login(self):
        cfg = mining.miner_config({"wallet": VALID, "pool": mining.P2POOL, "control_token": "test"})
        self.assertEqual(cfg["pools"][0]["url"], "127.0.0.1:3333")
        self.assertEqual(cfg["pools"][0]["user"], "x")
        self.assertFalse(cfg["pools"][0]["tls"])
        self.assertNotIn(VALID, json.dumps(cfg))

    def test_primary_address_for_p2pool(self):
        self.assertEqual(primary_address(VALID), VALID)
        for value in ["8" + VALID[1:], VALID + "1" * 11]:
            with patch("wallet.validate", return_value=value):
                with self.assertRaisesRegex(ValueError, "primaere"):
                    primary_address(value)

    def test_p2pool_start_defers_72h_until_node_and_pool_ready(self):
        data = {"wallet": VALID, "pool": mining.P2POOL, "stop_at": None, "start_requested": False}
        with patch.object(mining, "settings", return_value=data), \
             patch.object(mining.time, "time", return_value=100), \
             patch.object(mining.time, "sleep"), \
             patch.object(mining, "systemctl") as services, patch.object(mining, "status"), \
             patch.object(mining, "write_json") as write:
            mining.start()
            self.assertIsNone(write.call_args.args[1]["stop_at"])
            self.assertTrue(write.call_args.args[1]["start_requested"])
            self.assertIn(("start",), [call.args for call in services.call_args_list])
            self.assertTrue(any(call.kwargs.get("unit") == "blueprinthub-p2pool.service"
                                for call in services.call_args_list))

    def test_p2pool_readiness_waits_for_full_monero_sync(self):
        with patch.object(mining, "node_info", return_value={"synchronized": False, "height": 10, "target_height": 100}), \
             patch.object(mining.socket, "create_connection") as connect:
            self.assertIn("synchronisiert", mining.pool_readiness())
            connect.assert_not_called()

    def test_p2pool_readiness_requires_actual_stratum_job(self):
        class Socket:
            def __enter__(self): return self
            def __exit__(self, *args): pass
            def sendall(self, value): pass
            def makefile(self, *args): return io.BytesIO(self.reply)
        connection = Socket()
        with patch.object(mining, "node_info", return_value={"synchronized": True}), \
             patch.object(mining.socket, "create_connection", return_value=connection):
            connection.reply = b'{"result":{"job":{}}}\n'
            self.assertIn("Mining-Job", mining.pool_readiness())
            connection.reply = b'{"result":{"job":{"blob":"abcd","target":"ffffffff"}}}\n'
            self.assertIsNone(mining.pool_readiness())
            connection.reply = b'{"error":{"code":-1}}\n'
            with self.assertRaisesRegex(RuntimeError, "Readiness"):
                mining.pool_readiness()

    def test_only_cpu_no_msr_no_gpu_no_global_hugepages(self):
        cfg = mining.miner_config({"wallet": VALID, "pool": "pool.hashvault.pro:443", "control_token": "test"})
        self.assertFalse(cfg["opencl"]["enabled"])
        self.assertFalse(cfg["cuda"]["enabled"])
        self.assertFalse(cfg["randomx"]["wrmsr"])
        self.assertFalse(cfg["randomx"]["rdmsr"])
        self.assertFalse(cfg["cpu"]["huge-pages"])
        self.assertEqual(cfg["http"]["host"], "127.0.0.1")
        self.assertTrue(cfg["http"]["restricted"])
        self.assertTrue(cfg["pools"][0]["tls"])
        self.assertEqual(cfg["pools"][0]["coin"], "monero")

    def test_benchmark_has_no_pool_or_wallet(self):
        cfg = mining.miner_config({"wallet": "", "control_token": "test"}, benchmark=True)
        self.assertEqual(cfg["pools"], [])

    def test_model_schema_missing_activity_fails_closed(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            key = root / "key"
            key.write_text("private-test-key")
            cfg = root / "production.json"
            cfg.write_text(json.dumps({"LokaleKi": {"Aktiv": True, "SchluesselDatei": str(key),
                "BaseUrl": "http://127.0.0.1:8080/v1"}}))
            with patch.object(mining, "WEBSITE_CONFIG", cfg):
                for result in [[], [{}], [{"is_processing": None}]]:
                    with patch.object(mining, "http_json", return_value=result):
                        with self.assertRaises(ValueError):
                            mining.model_busy()
                with patch.object(mining, "http_json", return_value=[{"is_processing": True}]):
                    self.assertTrue(mining.model_busy())

    def test_no_wallet_never_starts_miner(self):
        with patch.object(mining, "settings", return_value={"wallet": ""}), \
             patch.object(mining, "update_status") as status, \
             patch.object(mining, "Miner") as miner:
            mining.guard()
            status.assert_called_once()
            self.assertEqual(status.call_args.args[0], "wallet-fehlt")
            miner.assert_not_called()

    def test_expired_test_never_starts_miner(self):
        with patch.object(mining, "settings", return_value={"wallet": VALID, "stop_at": 1}), \
             patch.object(mining, "update_status") as status, \
             patch.object(mining, "Miner") as miner:
            mining.guard()
            self.assertEqual(status.call_args.args[0], "test-beendet")
            miner.assert_not_called()

    def test_start_without_wallet_does_not_enable_service(self):
        with patch.object(mining, "settings", return_value={"wallet": ""}), \
             patch.object(mining, "systemctl") as systemctl:
            with self.assertRaisesRegex(ValueError, "Monero-Adresse"):
                mining.start()
            systemctl.assert_not_called()

    def test_resume_does_not_extend_test(self):
        data = {"wallet": VALID, "stop_at": 9999}
        with patch.object(mining, "settings", return_value=data), \
             patch.object(mining.time, "time", return_value=100), \
             patch.object(mining.time, "sleep"), \
             patch.object(mining, "systemctl"), patch.object(mining, "status"), \
             patch.object(mining, "write_json") as write:
            mining.start()
            write.assert_not_called()


class LoadAndControlTests(unittest.TestCase):
    def test_low_disk_space_prevents_monero_start(self):
        usage = type("Usage", (), {"free": 29 * 1024 ** 3})()
        with patch.object(p2pool_runtime, "binary", return_value=Path("/monerod")), \
             patch.object(p2pool_runtime.signal, "signal"), \
             patch.object(p2pool_runtime.shutil, "disk_usage", return_value=usage), \
             patch.object(p2pool_runtime.subprocess, "Popen") as process:
            with self.assertRaisesRegex(RuntimeError, "30GiB"):
                p2pool_runtime.run("node")
            process.assert_not_called()

    def test_benchmark_completion_checks_reference_hash_not_process_exit(self):
        line = "bench benchmark finished in 161.098 seconds (6207.4 h/s) hash sum = 898B6E0431C28A6B"
        result = mining.parse_benchmark(line)
        self.assertTrue(result["verified"])
        self.assertEqual(result["hashrate_hs"], 6207.4)
        self.assertFalse(mining.parse_benchmark(line.replace("898B6E0431C28A6B", "0000000000000000"))["verified"])
        self.assertIsNone(mining.parse_benchmark("bench press Ctrl+C to exit"))

    def test_short_background_cpu_burst_is_averaged_over_five_seconds(self):
        load = mining.WebsiteLoad()
        load.paths = [Path("/test/cpu.stat")]
        load.refresh_at = 1000
        with patch.object(mining.time, "monotonic", side_effect=[0, 0, 1, 1, 5, 5, 6, 6]), \
             patch.object(mining, "cpu_usage", side_effect=[0, 1, 1, 1]):
            self.assertEqual(load.sample(), 0)
            self.assertEqual(load.sample(), 1)
            self.assertAlmostEqual(load.sample(), 0.2)
            self.assertEqual(load.sample(), 0)

    def test_persistent_cpu_load_remains_visible(self):
        load = mining.WebsiteLoad()
        load.paths = [Path("/test/cpu.stat")]
        load.refresh_at = 1000
        with patch.object(mining.time, "monotonic", side_effect=[0, 0, 1, 1, 5, 5]), \
             patch.object(mining, "cpu_usage", side_effect=[0, 2, 10]):
            self.assertEqual(load.sample(), 0)
            self.assertEqual(load.sample(), 2)
            self.assertEqual(load.sample(), 2)

    def test_initialization_can_resume_after_long_safe_pause(self):
        miner = object.__new__(mining.Miner)
        miner.paused = miner.frozen = True
        miner.process = type("Process", (), {"pid": 123})()
        with patch.object(mining.os, "kill") as kill:
            miner.resume()
            self.assertFalse(miner.paused)
            self.assertFalse(miner.frozen)
            kill.assert_called_once_with(123, mining.signal.SIGCONT)

    def test_pause_stops_the_whole_miner_without_waiting_for_its_api(self):
        miner = object.__new__(mining.Miner)
        miner.paused = False
        miner.frozen = False
        miner.process = type("Process", (), {"pid": 123})()
        with patch.object(mining.os, "kill") as kill:
            miner.pause()
            miner.pause()
            self.assertTrue(miner.paused)
            self.assertTrue(miner.frozen)
            kill.assert_called_once_with(123, mining.signal.SIGSTOP)


if __name__ == "__main__":
    unittest.main()
