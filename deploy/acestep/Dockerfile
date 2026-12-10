# ACE-Step 1.5 XL auf einer Radeon VII (gfx906) – die Musikerzeugung von blueprinthub.org.
#
# Warum ein eigenes Abbild und kein einfaches „pip install“:
#
#  * Für gfx906 (Vega 20) gibt es kein offizielles PyTorch mehr; AMD führt die Karte
#    nicht mehr in der ROCm-Liste. Das Grundabbild bringt PyTorch 2.14.1 auf ROCm 7.14,
#    wo gfx906 wieder nativ enthalten ist – dieselbe Gemeinschaftsquelle wie beim
#    llama-Abbild des Sprachmodells. Ein HSA_OVERRIDE ist damit nicht nötig.
#
#  * ACE-Step schreibt in pyproject.toml „torch==2.10.0+cu128“ fest, also eine
#    NVIDIA-Fassung. Ein normales „pip install -e .“ wirft deshalb das ROCm-PyTorch
#    hinaus und zieht den ganzen CUDA-Stapel nach; die Grafikkarte ist danach
#    unsichtbar (gemessen: torch 2.12.1+cu130, cuda.is_available() == False).
#    Darum wird ausschließlich mit --no-deps aus der festgeschriebenen Liste
#    pakete.txt installiert – die Liste stammt aus einer Umgebung, in der ein
#    Lied nachweislich durchgelaufen ist.
FROM mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14

# Festgeschriebene Paketliste, ohne Abhängigkeitsauflösung: pip darf PyTorch nicht anfassen.
COPY pakete.txt /opt/pakete.txt
RUN pip install --no-cache-dir --break-system-packages --no-deps -r /opt/pakete.txt

# ACE-Step selbst und sein mitgeliefertes nano-vllm (wird nur gebraucht, wenn
# ACESTEP_LM_BACKEND=vllm gesetzt ist; wir fahren mit „pt“, siehe unten).
COPY quelle /opt/acestep-quelle
RUN pip install --no-cache-dir --break-system-packages --no-deps \
        /opt/acestep-quelle/acestep/third_parts/nano-vllm \
 && pip install --no-cache-dir --break-system-packages --no-deps /opt/acestep-quelle \
 && python3 -c "import torch, sys; sys.exit(0) if torch.version.hip else sys.exit('PyTorch wurde gegen eine NVIDIA-Fassung getauscht – pakete.txt prüfen')" \
 && python3 -c "import acestep.api_server, acestep.inference; print('ACE-Step importiert')"

# ffmpeg: ACE-Step schreibt MP3, AAC und OPUS ueber ffmpeg. Fehlt es, laeuft die
# Erzeugung vollstaendig durch und scheitert erst beim Speichern („MP3 export failed“) –
# gemessen beim ersten Probelauf. FLAC und WAV gingen auch ohne.
RUN apt-get update \
 && apt-get install -y --no-install-recommends ffmpeg \
 && rm -rf /var/lib/apt/lists/*

# setuptools nur wegen pkg_resources: pytorch_wavelets importiert es, und ohne das Paket
# scheitert der Import stillschweigend. Die Folge war schlimm und schwer zu finden - ACE-Step
# schaltet fuer Turbo die Wavelet-Korrektur (DCW) ein, sieht pytorch_wavelets nicht, warnt
# einmal und rechnet ohne. Bei kurzen Liedern faellt das kaum auf, bei zwei Minuten kam nur
# noch ein Brummen heraus (94 % der Energie unter 100 Hz). Siehe ACE-Step-Fehler #1259.
RUN pip install --no-cache-dir --break-system-packages --no-deps "setuptools==75.8.0" \
 && python3 -I -c "from pytorch_wavelets import DWT1DForward, DWT1DInverse; print('DCW ist einsatzbereit')"

COPY erzeugen.py /opt/erzeugen.py

# bfloat16 ist Pflicht: mit float16 läuft die Radeon VII über und liefert reine NaN
# (gemessen – ein ganzer Lauf mit 96000 NaN im Zwischenergebnis). Das Modell ist in
# bfloat16 trainiert; gfx906 rechnet bfloat16 ohne eigene Recheneinheit, aber richtig.
# Gegen Speicherbruchstuecke: beim Einlesen eines Ausgangsliedes (cover/repaint) wollte
# PyTorch 2,4 GB auf einmal, obwohl 2,4 GB nur noch in Bruchstuecken frei waren - der Lauf
# starb mit „CUDA out of memory“. expandable_segments gibt den Bloecken nach.
ENV PYTORCH_CUDA_ALLOC_CONF=expandable_segments:True \
    ACESTEP_ROCM_DTYPE=bfloat16 \
    ACESTEP_LM_BACKEND=pt \
    ACESTEP_PROJECT_ROOT=/modelle \
    ACESTEP_CHECKPOINTS_DIR=/modelle/checkpoints \
    MIOPEN_FIND_MODE=FAST \
    HF_HUB_OFFLINE=1 \
    PYTHONUNBUFFERED=1 \
    PYTHONDONTWRITEBYTECODE=1

WORKDIR /auftrag
ENTRYPOINT ["python3", "-I", "/opt/erzeugen.py"]
