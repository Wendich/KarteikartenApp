#!/usr/bin/env python3
"""Nur den Miner und seine Threads auf niedrigste CPU-Prioritaet setzen."""
import os
from pathlib import Path
import sys

root = Path(__file__).resolve().parent
os.nice(19)
os.sched_setscheduler(0, os.SCHED_IDLE, os.sched_param(0))
os.execv(str(root / "xmrig/xmrig"), [str(root / "xmrig/xmrig"), *sys.argv[1:]])
