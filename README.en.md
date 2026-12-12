[Русский](README.md) · **English**

![Lethen — portable clipboard manager for Windows](docs/media/banner-en.jpg)

# Lethen

**Portable clipboard manager for Windows 11 x64.** Save what you copy, find it when you need it, and paste it back into the app you’re using.

[**Download Lethen 1.0.0 for Windows**](https://github.com/DmitryHorizon/Lethen/releases/download/v1.0.0/Lethen-1.0.0-portable-win-x64.zip) · [Release notes](https://github.com/DmitryHorizon/Lethen/releases/tag/v1.0.0) · [Report an issue](https://github.com/DmitryHorizon/Lethen/issues)

## Features

### Library

Keep clipboard history, notes, and collections in one place. Filter text, links, images, and files, pin important items, and use drag and drop to organize them.

<details>
<summary>Watch the Library demo</summary>

![Library](docs/media/library.webp)

</details>

### Quick View

Press **Ctrl + Alt + V** to open history over your current app. Search for an item and press **Enter** to paste it. Emoji and special characters are available from the same window.

<details>
<summary>Watch the Quick View demo</summary>

![Quick View](docs/media/quick-view.webp)

</details>

### Screenshot capture and editing

Press **Ctrl + Alt + P**, then select part of the screen. Keep multiple captures open in tabs, add arrows, text, and numbered or lettered markers, and save the result as PNG. For sensitive areas, use an opaque fill.

<details>
<summary>Watch the screenshot editor demo</summary>

![Screenshot capture and editing](docs/media/screenshot-editor.webp)

</details>

### Text extraction from images

Press **Ctrl + Alt + T** and select text on screen, or select a region in the screenshot editor. The optional OCR module supports English and Russian. Edit the result and copy it or save it to history.

<details>
<summary>Watch the text extraction demo</summary>

![Text extraction from images](docs/media/text-extraction.webp)

</details>

### Voice dictation

Use **Ctrl + Alt + Space** to start and stop dictation. Choose GigaAM for Russian or Whisper for English and other supported languages. Review the transcript before pasting, copying, or saving it to history.

<details>
<summary>Watch the voice dictation demo</summary>

![Voice dictation](docs/media/voice-dictation.webp)

</details>

### Privacy and local encryption

Separate profiles keep their own history, notes, and collections. You can enable password protection and history encryption for each profile in Settings. Encryption is optional. Store the recovery key separately from the Lethen folder.

Clipboard history stays on your device. OCR and dictation run locally after you download the modules in **Settings → Local modules**. You can set a history retention period and exclude apps from capture. Settings also let you skip text that looks like a password.

## Get started

1. Download the [portable ZIP](https://github.com/DmitryHorizon/Lethen/releases/download/v1.0.0/Lethen-1.0.0-portable-win-x64.zip) and extract it to a writable folder.
2. Run **Lethen.exe**. The .NET runtime is included.
3. Press **Ctrl + Alt + V** to open Quick View. You can change shortcuts and choose a light, dark, or acrylic theme in Settings.

**Upgrading?** Exit Lethen from the system tray and back up the entire program folder. Extract the new archive over the program files, keeping `Data`, `Modules`, `Profiles`, and `settings.json`. To roll back, restore the full backup.

[Source archive](https://github.com/DmitryHorizon/Lethen/releases/download/v1.0.0/Lethen-1.0.0-source.zip) · [SHA-256 checksums](https://github.com/DmitryHorizon/Lethen/releases/download/v1.0.0/Lethen-1.0.0-SHA256SUMS.txt) · [All releases](https://github.com/DmitryHorizon/Lethen/releases)

**MIT · Copyright (c) 2026 Dmitry Horizon.** Third-party licenses are distributed with the app and its modules.
