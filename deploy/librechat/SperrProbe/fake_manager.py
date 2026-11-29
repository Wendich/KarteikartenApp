import fcntl
import json
import os
from pathlib import Path
import sys

root = Path(os.environ["BLUEPRINTHUB_MODEL_SWITCH_STATE_DIR"])
model = {
    "qwen35b": "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K",
    "devstral24b": "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M",
    "gptoss120b": "ggml-org/gpt-oss-120b-GGUF:MXFP4",
}[sys.argv[2]]
with (root / "intake.lock").open("a+b") as lock:
    try:
        fcntl.lockf(lock, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
    except BlockingIOError:
        sys.exit(6)
    (root / "modelle.json").write_text(json.dumps({"data": [{"id": model}]}))
    with (root / "manager-anfragen.txt").open("a") as log:
        log.write(sys.argv[2] + "\n")
