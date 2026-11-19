import fcntl
import json
import os
from pathlib import Path
import sys

root = Path(os.environ["BLUEPRINTHUB_MODEL_SWITCH_STATE_DIR"])
model = {
    "35b": "unsloth/Qwen3.6-35B-A3B-GGUF:Q6_K",
    "122b": "unsloth/Qwen3.5-122B-A10B-GGUF:UD-Q4_K_XL",
}[sys.argv[2]]
with (root / "intake.lock").open("a+b") as lock:
    try:
        fcntl.lockf(lock, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
    except BlockingIOError:
        sys.exit(6)
    (root / "modelle.json").write_text(json.dumps({"data": [{"id": model}]}))
    with (root / "manager-anfragen.txt").open("a") as log:
        log.write(sys.argv[2] + "\n")
