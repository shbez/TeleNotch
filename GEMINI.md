# Project: Native Windows Voice-Sync Teleprompter

## Project Overview
A native Windows desktop application that serves as a transparent teleprompter overlay. It sits directly under the laptop camera and automatically scrolls by matching the user's live speech to a pre-inputted script.

## Technical Stack
- **Language:** C#
- **Framework:** .NET 8.0/9.0/10.0 WPF (Windows Presentation Foundation)
- **Speech Engine:** System.Speech.Recognition (Native Windows Desktop Speech API)
- **Windowing:** Win32 API Interop (User32.dll) for advanced transparency and click-through.

## Core Features & Requirements

### 1. The "Floating" Window (Overlay)
- **Frameless:** No title bar, borders, or standard Windows chrome.
- **Topmost:** Must stay above all other applications (Zoom, Teams, Browsers).
- **Transparency:** Support per-pixel transparency (Background="Transparent").
- **Ghost Mode (Click-Through):** Toggleable state using WS_EX_TRANSPARENT to allow mouse clicks to pass through the prompter to underlying apps.
- **Positioning:** Default to top-center of the primary screen, directly under the webcam.

### 2. Speech Tracking Logic
- **Engine:** Use System.Speech.Recognition.SpeechRecognitionEngine.
- **Sync Method:** 
    - Convert the input script into a Grammar or use Choices for high-accuracy phrase matching.
    - Implement a "Progress Pointer" that tracks the current word/sentence index.
    - **Adaptive Velocity Scrolling:** Scroll velocity is derived from the user's real-time Words Per Minute (WPM) and font size heuristics.
    - **WPM Calculation:** Uses RecognitionResult.Audio.Duration for accurate speaking pace (120-160 range).
    - **Pause Behavior:** Scrolling stops immediately when speech is no longer detected.
- **Fuzzy Matching:** Handle minor mispronunciations or skips by looking ahead in the script (sliding window matching).

### 3. UI/UX (Pill Overlay)
- **System Tray Control:** Full control via tray icon menu (Ghost, Stealth, Zen modes and Exit).
- **Visuals:** Dark semi-transparent "Pill Overlay" (pill-shaped Border) behind text for readability.
- **Focus Zone:** Highlight the current line being spoken with scale/opacity transitions (Active: 1.05x scale, 1.0 opacity; Completed: 0.95x scale, 0.2 opacity).
- **Status Indicators:** 
    - **WPM Dot:** Neon Green (#39FF14) indicator in the right corner arc showing current speaking pace.
    - **Audio Waveform:** Vertical-bar style indicator in the left corner arc for real-time audio level feedback.
    - Indicators collapse automatically when no script is loaded.
- **Smooth Scrolling:** Uses CompositionTarget.Rendering for jitter-free, frame-synced vertical movement.
- **Manual Override:** Suspend programmatic scrolling for 500ms after user scroll events to allow manual adjustment.
- **Controls:** Minimalist overlay controls for Loading/Pasting Script, Adjusting Font Size, Toggling Ghost Mode, and Resetting speech.

## Implementation Roadmap

### Phase 1: Native Window Foundation [DONE]
- Setup WPF project with AllowsTransparency="True" and WindowStyle="None".
- Implement basic window dragging and "Always on Top" logic.

### Phase 2: Speech Recognition Integration [DONE]
- Implement System.Speech listener.
- Connect microphone input to the recognition engine.
- Create a basic "Console Log" to verify speech is being converted to text correctly.

### Phase 3: Advanced Text Alignment & Scrolling [DONE]
- Split script into logical segments (sentence splitting + 6-word chunks).
- Implement smooth velocity-based scrolling via CompositionTarget.Rendering.
- Link speech "Recognized" events to the "Progress Pointer".

### Phase 4: Win32 Interop & UI Refinement [DONE]
- Add SetWindowLong and GetWindowLong logic to enable/disable click-through functionality.
- Refine "Pill Overlay" aesthetics with corner-anchored status indicators and fluid transitions.

## AI Instructions for Cursor
- **Priority:** Native Windows performance and low latency.
- **Avoid:** Do NOT use Electron, React, or Web Speech APIs. Stay strictly within C#/.NET.
- **Error Handling:** Always ensure the Speech Engine is disposed of properly to avoid locking the microphone.
- **Threading:** Ensure UI updates (scrolling) happen on the Dispatcher thread via frame-synced loops, while speech recognition runs on a background thread.
