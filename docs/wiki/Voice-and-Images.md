# Voice and images

## Voice

![Settings → Voice](images/settings-voice.png)

### Dictation (🎙)

Click the microphone in the message box and speak. In the phone/desktop apps this uses on-device recognition; in a
browser it uses the browser's speech recognition. For private, high-quality transcription everywhere, set a
speech-to-text server (below).

### Read aloud (🔊)

Click 🔊 under any reply. Uses your system's voices, or a text-to-speech server. **Read replies aloud
automatically** speaks every reply.

### Live conversation (🎧)

The headphones button next to the mic starts a hands-free conversation: it listens, notices when you stop talking,
answers out loud, and listens again. Tap the circle to interrupt; **End** to hang up. With a speech-to-text server it
records and transcribes; otherwise it uses the browser's recognition.

### Voice settings

**Settings → General and models → Voice**:

| Setting | What to enter |
|---|---|
| **Language** | The language you speak. |
| **Speech-to-text server** | An OpenAI-compatible Whisper server, e.g. [speaches](https://github.com/speaches-ai/speaches): `http://localhost:8000` |
| **STT model** | The model name on that server. |
| **Text-to-speech server** | An OpenAI-compatible TTS server, e.g. Kokoro-FastAPI: `http://localhost:8880`. Leave empty to use this device's voices. |
| **TTS model** | The model name on that server. |
| **Voice** | Pick from the list. With a server, it's the server's voices (servers that list them, such as Kokoro-FastAPI; otherwise type the name). Without one, it's the voices on this device, with your language's first, or **Default voice** for your language. ↻ looks again. **🔊 Test voice** plays a sample. |

### Natural voices

The voices built into Windows sound robotic. **Settings → Voice → Natural voices → Set up natural voices** gives
Hearth Kokoro instead: natural-sounding voices that run on this computer, in Docker Desktop.

- Hearth downloads Kokoro-FastAPI once from GitHub's container registry: about 4.6 GB for the version that runs on an
  NVIDIA graphics card (used automatically when Docker can reach one), 1.5 GB for the one that runs on the processor
  (**Without the graphics card**).
- It runs as the `hearth-kokoro` container, listening only on this computer (`http://localhost:8880`), and starts
  whenever Docker Desktop does. Hearth then reads aloud with it; pick one of its voices (`af_heart` to start) in the
  **Voice** list.
- When Kokoro can't be reached (Docker Desktop isn't running), replies are read with the device's voice instead.
- **Move to the graphics card** switches a processor setup over; **Remove** takes Kokoro away (and **Remove and delete
  the download** frees the space), and Hearth goes back to the device's voices.
- Docker Desktop is free for personal use and small businesses; larger organizations need a paid subscription.

Kokoro's voice names start with the language and gender (`af_` American English female, `bm_` British English male),
so the lists show them as words: `bf_emma` is "Emma (British English, female)". Each bot can have its own voice:
**Bots → (bot) → Profile → Voice**.

Voices marked **online** (such as Microsoft's "Online (Natural)" voices in Edge) send the text to their provider to be
spoken; the others speak on the device. Windows adds voices under **Settings → Time & language → Speech**. A device
voice is remembered by name: on a device without it, Hearth uses that device's default voice for your language. The
phone app always uses the phone's own voice for your language.

Fully local voices with Docker:

```bash
docker compose --profile voice up -d
```

then set `http://speaches:8000` (speech-to-text) and `http://kokoro:8880` (text-to-speech). Outside Docker, use
`localhost` and the ports you published.

### Voice memos and recordings

Drop an audio file into a chat, or send a voice note in Telegram, and Hearth transcribes it; the bot then summarizes
it and lists action items. It uses the speech-to-text server above if set, otherwise whisper.cpp on this computer
(private and offline). **Set up local transcription** gets it ready:

| Computer | What setup does |
|---|---|
| Windows | Downloads whisper.cpp (9 MB) and ffmpeg (115 MB) from their official GitHub releases into Hearth's data folder (`tools`). No admin rights needed, nothing installed system-wide. |
| macOS | Installs whisper.cpp with Homebrew. Install ffmpeg first (`brew install ffmpeg`). |
| Linux | Install `ffmpeg` and whisper.cpp (`whisper-cli` on the `PATH`) yourself first. |

Every platform then downloads an English speech model (148 MB) into the `models/whisper` folder, and setup runs a
short test transcription. Each download is pinned to an exact release and checked against its SHA-256 checksum; a
download that doesn't match is thrown away.

If setup on Windows says a **Visual C++ Redistributable** is missing, install it from Microsoft
(`https://aka.ms/vs/17/release/vc_redist.x64.exe`) or ask IT. If your organization only allows approved programs, ask
IT to allow whisper.cpp and ffmpeg in Hearth's data folder, or use a speech-to-text server instead.

## Images

### Sending images

Attach a picture with ＋ and ask about it. This needs a vision model, such as `gemma3`, `qwen2.5vl`, `llava`,
`llama3.2-vision`, or a Claude/OpenAI model. The model picker shows 👁 for models that understand images. Images are
shrunk on your device before sending.

### Generating images

![Settings → Web and images](images/settings-web.png)

**Settings → General and models → Web and images → Image generation** connects your own Stable Diffusion server:

- **AUTOMATIC1111 / Forge** — start it with `--api` (default port 7860).
- **ComfyUI** — default port 8188; pick a checkpoint.

Enter the address, click **Test & list models**, choose a model, and optionally set **Width**, **Height**, **Steps**,
**CFG** and a **Negative prompt**.

Then ask for a picture in a chat, or type:

```
/imagine a lighthouse at dusk, oil painting
```

Bots need the **Images** ability to generate pictures themselves. Generated images show up in
[Library → Files](Documents-and-Files.md#files).
