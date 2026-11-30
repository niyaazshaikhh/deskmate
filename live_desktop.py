import asyncio
import io
import os
import re
import threading
import time
from pathlib import Path

import keyboard
import mss
import numpy as np
from PIL import Image
import pygetwindow as gw
import sounddevice as sd
from google import genai
from google.genai import types

VERSION_FALLBACK = "0.1.0"
VERSION_PATTERN = re.compile(r"(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\Z")


def load_app_version() -> str:
    """Read the plain MAJOR.MINOR.PATCH version, falling back safely if invalid."""
    try:
        version_path = Path(__file__).resolve().parent / "VERSION"
        version = version_path.read_text(encoding="ascii").strip()
    except (OSError, RuntimeError, UnicodeError):
        return VERSION_FALLBACK

    if VERSION_PATTERN.fullmatch(version):
        return version
    return VERSION_FALLBACK


APP_VERSION = load_app_version()

# Audio Configuration
CHANNELS = 1
SEND_SAMPLE_RATE = 16000
RECEIVE_SAMPLE_RATE = 24000
CHUNK_SIZE = 1024

# Model Configuration
MODEL_ID = "gemini-3.8-live"
HOTKEY = "ctrl+alt+g"

SYSTEM_PROMPT = (
    "You are a helpful Windows desktop assistant watching a specific application window shared by the user. "
    "They work across Eclipse (Python), Excel, Word, and File Explorer. "
    "Keep spoken answers concise, practical, and reference exact line numbers, errors, or cells when visible."
)

if not os.environ.get("GEMINI_API_KEY"):
    raise RuntimeError("GEMINI_API_KEY environment variable not set.")

client = genai.Client(http_options={"api_version": "v1beta"})

is_streaming = False
stop_event = threading.Event()
last_speaker_time = 0.0
target_window_title = None


def capture_locked_window_jpeg() -> bytes | None:
    """Captures ONLY the locked application window if it is currently active and visible."""
    if not target_window_title:
        return None

    active = gw.getActiveWindow()
    # Privacy guard: if you switch to a different window (e.g., email/passwords), pause video!
    if active is None or active.title != target_window_title or active.isMinimized:
        return None

    # Clamp coordinates to valid screen bounds
    left = max(0, active.left)
    top = max(0, active.top)
    width = active.width
    height = active.height

    if width <= 10 or height <= 10:
        return None

    region = {"left": left, "top": top, "width": width, "height": height}

    with mss.MSS() as sct:
        sct_img = sct.grab(region)
        img = Image.frombytes("RGB", sct_img.size, sct_img.bgra, "raw", "BGRX")
        img.thumbnail((1280, 720))
        buf = io.BytesIO()
        img.save(buf, format="JPEG", quality=80)
        return buf.getvalue()


async def send_screen_loop(session):
    """Streams frames of the locked window at ~1 FPS; pauses automatically when unfocused."""
    was_paused = False
    try:
        while not stop_event.is_set():
            jpeg_bytes = await asyncio.to_thread(capture_locked_window_jpeg)
            if jpeg_bytes is not None:
                if was_paused:
                    print(f"\n[RESUMED] Sharing '{target_window_title}'")
                    was_paused = False
                await session.send_realtime_input(
                    video=types.Blob(data=jpeg_bytes, mime_type="image/jpeg")
                )
            else:
                if not was_paused:
                    print("\n[PRIVACY PAUSE] Target app unfocused/minimized — screen frames paused.")
                    was_paused = True
            await asyncio.sleep(1.0)
    except asyncio.CancelledError:
        pass
    except Exception as e:
        if not stop_event.is_set():
            print(f"\n[SCREEN ERROR] {e}")


async def send_audio_loop(session, mic_stream, audio_queue):
    """Streams mic audio, muting briefly while speakers play to avoid self-interruption."""
    last_dot = 0.0
    try:
        while not stop_event.is_set():
            data, _ = await asyncio.to_thread(mic_stream.read, CHUNK_SIZE)

            is_gemini_speaking = (not audio_queue.empty()) or (
                time.time() - last_speaker_time < 0.4
            )
            if is_gemini_speaking:
                silent_bytes = np.zeros_like(data).tobytes()
                await session.send_realtime_input(
                    audio=types.Blob(
                        data=silent_bytes,
                        mime_type=f"audio/pcm;rate={SEND_SAMPLE_RATE}",
                    )
                )
                continue

            volume = np.abs(data).mean()
            if volume > 300 and (time.time() - last_dot) > 0.5:
                print(".", end="", flush=True)
                last_dot = time.time()

            await session.send_realtime_input(
                audio=types.Blob(
                    data=data.tobytes(),
                    mime_type=f"audio/pcm;rate={SEND_SAMPLE_RATE}",
                )
            )
    except asyncio.CancelledError:
        pass
    except Exception as e:
        if not stop_event.is_set():
            print(f"\n[MIC ERROR] {e}")


async def receive_audio_loop(session, audio_queue):
    """Continuously receives Gemini turns across the session."""
    try:
        while not stop_event.is_set():
            async for response in session.receive():
                if stop_event.is_set():
                    break
                if response.data is not None:
                    await audio_queue.put(response.data)
                if response.server_content:
                    if response.server_content.output_transcription:
                        txt = response.server_content.output_transcription.text
                        if txt:
                            print(txt, end="", flush=True)
                    if response.server_content.interrupted:
                        while not audio_queue.empty():
                            audio_queue.get_nowait()
                        print("\n[INTERRUPTED]")
                    if response.server_content.turn_complete:
                        print("\n[GEMINI] Listening...")
            await asyncio.sleep(0.05)
    except asyncio.CancelledError:
        pass
    except Exception as e:
        if not stop_event.is_set():
            print(f"\n[AUDIO RECEIVE ERROR] {e}")


async def play_audio_loop(audio_queue, speaker_stream):
    """Plays queued audio chunks smoothly."""
    global last_speaker_time
    try:
        while not stop_event.is_set():
            chunk = await audio_queue.get()
            last_speaker_time = time.time()
            audio_array = np.frombuffer(chunk, dtype=np.int16)
            await asyncio.to_thread(speaker_stream.write, audio_array)
            last_speaker_time = time.time()
    except asyncio.CancelledError:
        pass


async def run_live_session():
    """Manages the WebSocket session, audio hardware, and single-window capture."""
    mic_info = sd.query_devices(kind="input")
    spk_info = sd.query_devices(kind="output")
    print(f"[AUDIO] Mic: {mic_info['name']} | Speaker: {spk_info['name']}")
    print(f"[LOCKED WINDOW] Sharing ONLY: '{target_window_title}'")

    mic_stream = sd.InputStream(
        samplerate=SEND_SAMPLE_RATE,
        channels=CHANNELS,
        dtype="int16",
        blocksize=CHUNK_SIZE,
    )
    speaker_stream = sd.OutputStream(
        samplerate=RECEIVE_SAMPLE_RATE,
        channels=CHANNELS,
        dtype="int16",
    )

    mic_stream.start()
    speaker_stream.start()
    audio_queue = asyncio.Queue()

    config = types.LiveConnectConfig(
        response_modalities=[types.Modality.AUDIO],
        output_audio_transcription=types.AudioTranscriptionConfig(),
        system_instruction=types.Content(
            parts=[types.Part.from_text(text=SYSTEM_PROMPT)]
        ),
    )

    print(f"\n[LIVE] Connected to {MODEL_ID}. Press {HOTKEY.upper()} to stop.\n")

    try:
        async with client.aio.live.connect(model=MODEL_ID, config=config) as session:
            await session.send_client_content(
                turns=[
                    types.Content(
                        role="user",
                        parts=[
                            types.Part.from_text(
                                text="Say 'Ready when you are' so I know you see my window."
                            )
                        ],
                    )
                ],
                turn_complete=True,
            )

            tasks = [
                asyncio.create_task(send_screen_loop(session)),
                asyncio.create_task(send_audio_loop(session, mic_stream, audio_queue)),
                asyncio.create_task(receive_audio_loop(session, audio_queue)),
                asyncio.create_task(play_audio_loop(audio_queue, speaker_stream)),
            ]
            while not stop_event.is_set():
                await asyncio.sleep(0.2)

            for task in tasks:
                task.cancel()
    except Exception as e:
        print(f"\n[ERROR] Session ended: {e}")
    finally:
        mic_stream.stop()
        mic_stream.close()
        speaker_stream.stop()
        speaker_stream.close()
        print(f"\n[PAUSED] Live sharing stopped. Press {HOTKEY.upper()} on any window to start again.\n")


def session_worker():
    global is_streaming
    stop_event.clear()
    asyncio.run(run_live_session())
    is_streaming = False


def toggle_live_assistant():
    global is_streaming, target_window_title
    if not is_streaming:
        active = gw.getActiveWindow()
        if active is None or not active.title.strip():
            print("\n[WARNING] Click inside an application window before pressing Ctrl+Alt+G.")
            return
        target_window_title = active.title
        is_streaming = True
        threading.Thread(target=session_worker, daemon=True).start()
    else:
        print("\n[STOPPING] Closing live stream...")
        stop_event.set()


if __name__ == "__main__":
    print("====================================================")
    print(f" DeskMate v{APP_VERSION}")
    print(" Gemini Single-Window Live Assistant (Privacy Mode)")
    print(f" 1. Click inside Eclipse, Excel, Word, or Explorer")
    print(f" 2. Press [{HOTKEY.upper()}] to lock & share ONLY that app")
    print(" Press Ctrl+C in this window to exit completely")
    print("====================================================")

    keyboard.add_hotkey(HOTKEY, toggle_live_assistant)

    try:
        while True:
            time.sleep(1)
    except KeyboardInterrupt:
        stop_event.set()
        print("\nExited.")
