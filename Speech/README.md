# Markwardt.LiveAi.Speech

Turns recorded speech into text with [Whisper](https://github.com/ggml-org/whisper.cpp) on this machine, so nothing recorded leaves it.

```csharp
SpeechReader speech = new("/home/me/.local/share/my-app/models");
string prompt = await speech.Transcribe("recording.wav");
```

- A recording is a WAV file (16 bit whole numbers or 32 bit floating point, any rate, any number of channels) of at most 100 MiB.
- The model is downloaded from Hugging Face into the given folder the first time it is needed. Call `Prepare` to do that beforehand. `SpeechModel` picks a smaller and faster or a larger and more exact one.
- The language is recognised, or given as a code such as `en`.
- One recording is read at a time; further calls wait.
