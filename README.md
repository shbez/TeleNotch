# Project: Native Windows Voice-Sync Teleprompter

## Project Overview
A native Windows desktop application that serves as a transparent teleprompter overlay. It sits directly under the laptop camera and automatically scrolls by matching the user's live speech to a pre-inputted script.

## Technical Stack
- **Language:** C#
- **Framework:** .NET 8.0/9.0 WPF (Windows Presentation Foundation)
- **Speech Engine:** System.Speech.Recognition (Native Windows Desktop Speech API)
- **Windowing:** Win32 API Interop (User32.dll) for advanced transparency and click-through.

## Core Features & Requirements

### 1. The "Floating" Window (Overlay)
- **Frameless:** No title bar, borders, or standard Windows chrome.
- **Topmost:** Must stay above all other applications (Zoom, Teams, Browsers).
- **Transparency:** Support per-pixel transparency (Background="Transparent").
- **Ghost Mode (Click-Through):** Toggleable state using `WS_EX_TRANSPARENT` to allow mouse clicks to pass through the prompter to underlying apps.
- **Positioning:** Default to top-center of the primary screen, directly under the webcam.

### 2. Speech Tracking Logic
- **Engine:** Use `System.Speech.Recognition.SpeechRecognitionEngine`.
- **Sync Method:** 
    - Convert the input script into a `Grammar` or use `Choices` for high-accuracy phrase matching.
    - Implement a "Progress Pointer" that tracks the current word/sentence index.
    - **Pause Behavior:** Scrolling must stop immediately when speech is no longer detected.
- **Fuzzy Matching:** Handle minor mispronunciations or skips by looking ahead in the script (sliding window matching).

### 3. UI/UX
- **Visuals:** Dark semi-transparent background behind text for readability.
- **Focus Zone:** Highlight the current line being spoken (e.g., change color to yellow or increase font weight).
- **Smooth Scrolling:** Use WPF `DoubleAnimation` or `CompositionTarget.Rendering` for jitter-free vertical text movement.
- **Controls:** Minimalist overlay controls for:
    - Loading/Pasting Script.
    - Adjusting Font Size.
    - Toggling "Ghost Mode".
    - Resetting/Calibrating speech.

## Implementation Roadmap

### Phase 1: Native Window Foundation
- Setup WPF project with `AllowsTransparency="True"` and `WindowStyle="None"`.
- Implement basic window dragging and "Always on Top" logic.

### Phase 2: Speech Recognition Integration
- Implement `System.Speech` listener.
- Connect microphone input to the recognition engine.
- Create a basic "Console Log" to verify speech is being converted to text correctly.

### Phase 3: Text Alignment & Scrolling
- Split script into logical segments.
- Link speech "Recognized" events to `ScrollViewer.ScrollToVerticalOffset`.
- Implement smooth interpolation so the text doesn't "jump."

### Phase 4: Win32 Interop
- Add `SetWindowLong` and `GetWindowLong` logic to enable/disable click-through functionality.

## AI Instructions for Cursor
- **Priority:** Native Windows performance and low latency.
- **Avoid:** Do NOT use Electron, React, or Web Speech APIs. Stay strictly within C#/.NET.
- **Error Handling:** Always ensure the Speech Engine is disposed of properly to avoid locking the microphone.
- **Threading:** Ensure UI updates (scrolling) happen on the Dispatcher thread, while speech recognition runs on a background thread.
