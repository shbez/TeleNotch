# Native Windows Voice-Sync Teleprompter

## Project Overview
A native Windows desktop application that serves as a transparent teleprompter overlay. It sits directly under the laptop camera and automatically scrolls by matching the user's live speech to a pre-inputted script.

## Technical Stack
- **Language:** C#
- **Framework:** .NET 8.0/9.0/10.0 WPF (Windows Presentation Foundation)
- **Speech Engine:** System.Speech.Recognition (Native Windows Desktop Speech API)
- **Windowing:** Win32 API Interop (User32.dll) for advanced transparency and click-through.

## Core Features & Requirements

### 1. The "Floating" Pill Overlay
- **Frameless:** No title bar, borders, or standard Windows chrome.
- **Topmost:** Stays above all other applications (Zoom, Teams, Browsers).
- **Transparency:** Support per-pixel transparency with a dark-glass effect.
- **Ghost Mode (Click-Through):** Toggleable state using WS_EX_TRANSPARENT to allow mouse clicks to pass through the prompter to underlying apps.
- **Positioning:** Default to top-center of the primary screen, directly under the webcam.

### 2. Speech Tracking Logic
- **Engine:** System.Speech.Recognition.SpeechRecognitionEngine.
- **Sync Method:** 
    - High-accuracy phrase matching using Choices.
    - **Adaptive Velocity Scrolling:** Scroll velocity is derived from real-time Words Per Minute (WPM) and font size heuristics.
    - **WPM Calculation:** Uses RecognitionResult.Audio.Duration for precise speaking pace tracking.
    - **Manual Override:** Suspend programmatic scrolling for 500ms after user scroll events.
- **Fuzzy Matching:** Handles minor mispronunciations or skips by looking ahead in the script.

### 3. UI/UX Refinement
- **System Tray Integration:** Toggle Ghost, Stealth, and Zen modes directly from the taskbar tray icon.
- **Visuals:** Dark semi-transparent pill container with 30px corner radius.
- **Focus Zone:** Highlights the current segment with scale and opacity transitions (Active: 1.05x scale / 1.0 opacity; Completed: 0.95x scale / 0.2 opacity).
- **Status Indicators:**
    - **WPM Indicator:** Neon Green (#39FF14) Pace indicator in the right corner.
    - **Waveform Indicator:** Vertical-bar style audio level feedback in the left corner.
    - Indicators collapse automatically when idle or without a script.
- **Smooth Scrolling:** Frame-synced movement via CompositionTarget.Rendering for sub-pixel accuracy.

## Implementation Roadmap

### Phase 1: Native Window Foundation [Completed]
- Setup WPF project with transparency and borderless styling.
- Implement window dragging and "Always on Top" behavior.

### Phase 2: Speech Recognition Integration [Completed]
- Implement System.Speech listener and default audio device input.
- Connect microphone input to the recognition engine.

### Phase 3: Advanced Text Alignment & Scrolling [Completed]
- Script parsing into logical 6-word segments.
- Velocity-based scrolling engine implementation.
- Syncing speech "Recognized" events to the progress pointer.

### Phase 4: Win32 Interop & UI Refinement [Completed]
- Click-through (Ghost Mode) logic implementation.
- Refined pill aesthetics with corner-anchored status indicators.
