# Sign Language Learning App — Project Design & Architecture Reference

## 1. Project Overview & Design Choices

* **Concept:** A Duolingo-inspired, 2D-only gamified sign language learning mobile application built for a CS minor project.
* **Target Platform:** Mobile (Android focus) with 2D UI and real-time hand tracking.
* **Core Stack:** Unity 2022.3 LTS, MediaPipe Unity Plugin (`v0.16.3`), MediaPipe Hand Landmarker (21 landmarks), and Unity MCP connectivity.
* **Why 2D Only:**
* Maps MediaPipe normalized `x` and `y` coordinates (`0.0`–`1.0`) directly to UI/screen space without 3D perspective or frustum math.
* Keeps overlays crisp on a 2D Canvas (`RawImage` webcam feed with 2D skeleton markers/lines and real-time pass/fail color feedback).
* Retains MediaPipe's `z` coordinate in C# for forward/backward finger-curl cues while keeping rendering lightweight.



### Key Setup & Compatibility Notes

* **Unity Version:** Stick with **Unity 2022.3 LTS** for the MediaPipe Unity Plugin (`v0.16.3`). Importing `.unitypackage` directly in Unity 6 (`com.unity.ugui` 2.0.0) is known to hit `EventSystem.uiToolkitInterop` compile errors.
* **Offline Package Handling:** `.unitypackage` unpacks directly into `Assets/` rather than using Unity Package Manager dependency resolution, so verify required Unity UI/package dependencies, enable **Allow 'unsafe' Code** in Player Settings, and place model files in `Assets/StreamingAssets/` for builds.
* **Coordinate & Aspect Alignment:** Flip Y (`1f - y`) when moving from top-left vision space to bottom-left 2D UI space, mirror X (`1f - x`) for a natural selfie/mirror feel, and match the webcam `RawImage` aspect ratio to prevent edge drift.
* **Android Build Essentials:** Target **ARM64** with **IL2CPP**, configure `StreamingAssets` loading, and ensure `libstdc++_shared.so` is included for `v0.16.3` Android builds.

---

## 2. Learning Progression & Exercise Modes

The curriculum scaffolds learners from passive recognition to unassisted signing and multi-step phrases:

| Tier | Mode | Camera / Overlay Behavior | Learning Goal |
| --- | --- | --- | --- |
| **1** | **Multiple Choice (`MultipleChoice`)** | No live camera grading required; shows sign visual/prompt and choices (`A`, `B`, etc.). | Build visual meaning association and give the camera a break. |
| **2** | **Guided Sign (`GuidedSign`)** | Live 2D webcam + skeleton overlay + reference/ghost guide; fills hold meter when target sign matches above confidence threshold. | Teach hand/finger placement with visual scaffolding. |
| **3** | **Unassisted Sign (`UnassistedSign`)** | Live 2D webcam + skeleton overlay + hold meter, with reference/ghost guide hidden. | Test independent recall and muscle memory. |
| **4** | **Sequence Sign (`SequenceSign`)** | Steps through an ordered list of target signs (`0` to `Length - 1`) for words or short phrases with step progress (`1/N`). | Chain single signs into words and short sentences. |

* **Practical Scope Note:** Start static 21-landmark matching with single static signs and represent words/short sentences as ordered pose sequences (`string[]`) before tackling complex dynamic motion or full grammar.

---

## 3. Four-Phase Development Roadmap

| Phase | Focus Area | Core Deliverables | Exit Verification |
| --- | --- | --- | --- |
| **1** | **2D Hand Tracker & Overlay** | `HandTrackerService.cs` (`IsHandDetected`, 21 `NormalizedLandmarks`, mirrored & aspect-matched `RawImage`) and `HandSkeletonOverlay2D.cs` (21 UI dots + connecting lines). | Zero console errors; live hand and fingers track smoothly in Play Mode with proper X/Y alignment. |
| **2** | **Gesture Classifier & Recorder** | Wrist- and scale-normalized landmark vector, `GestureRecognizer.cs` (`PredictedSign`, `Confidence`), and `SignSampleRecorder.cs` (JSON sample capture). | Holding a recorded sign reliably updates `PredictedSign` and `Confidence`. |
| **3** | **Duolingo Gameplay Loop** | `LessonData` / `ExerciseData`, `LessonGameManager.cs` (hearts, XP, streaks, hold fill, JSON save/load), and UI controllers (`McqExerciseUI.cs`, `CameraSignExerciseUI.cs`, `SequenceProgressUI.cs`). | Full lesson plays end-to-end across MCQ, guided, unassisted, and sequence exercises, persisting progress. |
| **4** | **Mobile & Build Polish** | `640x480` or `480x360` camera target, camera pause/resume on non-camera screens, `StreamingAssets` asset paths, zero per-frame allocations in `Update()`, and APK checklist. | Camera pauses outside signing screens; no GC spikes from per-frame allocations; Android build checklist verified. |

---

## 4. Antigravity Execution Prompts (Run One Phase at a Time)

### Phase 1 Prompt — 2D Hand Tracking & Skeleton Overlay

> I am building a 2D Unity 2022 project with MediaPipe already imported and MCP connected. Inspect my project structure, MediaPipe hand tracking scripts/samples, and Console errors first. Build ONLY Phase 1—a minimal 2D hand-tracking scene setup with no menus, no gameplay, and no gesture classification:
> 1. Create a `HandTrackerService.cs` component that captures the webcam onto a 2D UI `RawImage` (mirrored horizontally, aspect-ratio matched) and exposes `bool IsHandDetected` and `Vector3[] NormalizedLandmarks` (21 points).
> 2. Create a `HandSkeletonOverlay2D.cs` component that maps the 21 landmarks onto 21 2D UI dots and connecting lines over the `RawImage` (converting top-left vision coordinates to bottom-left 2D UI space).
> 3. Set up the 2D scene objects and Inspector references via MCP where possible, and list any manual steps needed in the Editor.
> 
> 

### Phase 2 Prompt — Gesture Recognition & Sample Recorder

> Now build Phase 2 on top of `HandTrackerService.cs` for a 2D sign language learning game:
> 1. Normalize the 21 hand landmarks relative to the wrist and hand scale so distance from the camera does not break recognition.
> 2. Create a `GestureRecognizer.cs` system that compares live normalized landmarks against stored sign templates/samples and outputs `string PredictedSign` and `float Confidence` (`0` to `1`).
> 3. Include a simple developer/tester sample recorder (`SignSampleRecorder.cs`) that lets me record and save labeled sign samples to JSON so I can train/test signs easily without external tools.
> 
> 

### Phase 3 Prompt — Duolingo-Style Lesson Loop (MCQ $\rightarrow$ Guided $\rightarrow$ Unassisted $\rightarrow$ Sequences)

> Now build Phase 3—a Duolingo-style 2D lesson system in Unity 2022 using `HandTrackerService.cs` and `GestureRecognizer.cs`:
> 1. Define data structures (`LessonData` and `ExerciseData`) supporting four exercise types:
> * `MultipleChoice`: show a sign visual/prompt and 4 answer choices (`A`, `B`, etc.) without needing live camera grading.
> * `GuidedSign`: ask the user to sign a target letter/word while showing a 2D reference/overlay guide on the webcam view, filling a hold meter when `PredictedSign == target` and `Confidence >= threshold`.
> * `UnassistedSign`: same target sign check, but hide the reference/overlay guide so the user must recall and form the sign on their own.
> * `SequenceSign`: given an ordered list of signs (for a word or short sentence), step through each target sign one by one (`currentIndex` from `0` to `sequence.Length - 1`), locking in each step after a short hold duration until the full word/sentence is completed.
> 
> 
> 2. Create `LessonGameManager.cs` to run exercises in order, track hearts/lives, XP, streaks, and hold-progress fill, and save/load progress locally via JSON.
> 3. Build modular 2D UI controllers (`McqExerciseUI.cs`, `CameraSignExerciseUI.cs`, `SequenceProgressUI.cs`) cleanly separated from game state so each mode can be toggled without duplicating logic.
> 
> 

### Phase 4 Prompt — Mobile Readiness & Build Checks

> Now review and refine the project for mobile (Android) in Phase 4 without breaking PC Play Mode:
> 1. Configure camera capture (`640x480` or `480x360` target resolution) and add clean start/pause/resume hooks so the webcam pauses during non-camera screens (menus, multiple-choice cards, results) to save battery and heat.
> 2. Ensure `StreamingAssets` asset loading is supported for model/data files rather than Editor-only `Local` paths, and avoid per-frame allocations inside `Update()`.
> 3. Check Console/build settings via MCP and give me a checklist of manual Android Player Settings (such as `ARM64`, `IL2CPP`, and `libstdc++_shared.so`) to verify before building an APK.
> 
> 

---

## 5. Mobile Performance & Workflow Guardrails

* **Cap Camera Resolution:** Request `640x480` or `480x360` (`30 FPS`) instead of full HD to save pixel copy overhead.
* **Async Single-Hand Tracking:** Use `numHands = 1` (unless teaching two-handed signs) and `LIVE_STREAM` mode so busy frames drop cleanly without blocking UI input.
* **Pause Camera Between Screens:** Call `webCamTexture.Pause()` during multiple-choice questions, explanations, and menus to reduce heat and battery drain.
* **Zero Per-Frame Allocations:** Reuse pre-allocated arrays/textures instead of allocating new objects inside `Update()` or frame callbacks.
* **Back Up Before Major Changes:** Commit or back up the project before running each phase or modifying Player/Graphics settings, and never edit files inside `Library/PackageCache`.