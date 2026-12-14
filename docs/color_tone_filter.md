# Color Tone Filter — How It Works

> **How it's built:** Extended URP's rendering pipeline with a custom `ScriptableRendererFeature` that injects a full-screen ping-pong blit pass via Unity 6's RenderGraph API, driven by a custom HLSL shader that applies saturation, brightness, contrast, and gel tint math per-pixel on the camera's color buffer.

## Tech Stack

| Technology | Role |
|---|---|
| **URP — Universal Render Pipeline** | Unity's scriptable render pipeline; controls the entire frame render sequence |
| **`ScriptableRendererFeature`** | URP extension point; injects custom passes into the pipeline at a defined event |
| **`ScriptableRenderPass` + RenderGraph** | Unity 6's declarative GPU task graph; passes are recorded then executed by the driver |
| **Full-screen ping-pong blit** | Technique: copy color buffer → temp RT, run shader from temp RT back to color buffer |
| **HLSL / `Blit.hlsl`** | GPU-side shader language; `Blit.hlsl` provides the URP-compatible fullscreen vertex pass |
| **`Material.Set*` → GPU uniforms** | CPU→GPU data channel; C# writes float/color values into the material, the shader reads them as uniforms |
| **`[ExecuteAlways]`** | Unity attribute; enables MonoBehaviour lifecycle calls in Edit mode for live editor preview |
| **`[CustomEditor]` + `Undo.RecordObject`** | Unity Editor API; draws custom Inspector UI and integrates with the editor undo stack |

---

## The Big Picture

When your game renders a frame, Unity draws everything (2D objects, UI, etc.) to a texture in memory called the **color buffer**. Normally this buffer goes straight to your screen. The Color Tone Filter intercepts it at the last moment, runs every pixel through a color math formula, and replaces the buffer with the tinted result — before it reaches the screen.

This is called a **full-screen blit**, and it requires three pieces working together:

```
ColorTone.shader       — the color math formula (runs on the GPU)
ColorToneRendererFeature — tells URP when and how to run that formula
ColorToneFilter.cs     — MonoBehaviour you put in the scene to control everything
```

---

## What is `Renderer2D.asset`?

Unity's **Universal Render Pipeline (URP)** has a settings file called a **Renderer Data** asset. For this project it's `Assets/Settings/Renderer2D.asset`.

This file is the **recipe** for how URP draws each frame. It stores:
- What background color to clear with
- What rendering layers to use
- A list of **Renderer Features** — extra steps URP should perform every frame

Think of it like a pipeline checklist. Every frame URP walks down this checklist in order:
1. Clear the screen
2. Draw opaque objects
3. Draw transparent objects
4. Run post-processing
5. *(your custom steps here)*
6. Output to screen

`ColorToneRendererFeature` is one of those custom steps you added to the list. URP calls into it every frame automatically.

---

## What is `ColorTone.shader`?

A **shader** is a small program that runs directly on the GPU. Instead of running once on the CPU, it runs in parallel for every pixel on the screen simultaneously.

The `ColorTone.shader` file contains one fragment function (`Frag`) that receives a pixel's color and returns a new color. It applies four math operations in sequence:

```
Input pixel color
    ↓
1. Saturation  — blend between grayscale and full color
2. Brightness  — multiply everything brighter or darker
3. Contrast    — pull colors away from or toward middle gray (0.5)
4. Gel Tint    — multiply toward your chosen tone color by intensity
    ↓
Output pixel color (now tinted)
```

The shader reads its parameters (`_ToneColor`, `_Intensity`, etc.) from the **Material** assigned to the renderer feature. The Material is how CPU-side code (C#) talks to the GPU-side program (shader).

**Why `Custom/ColorTone`?**
The name before the `/` is just the category in Unity's shader picker dropdown. `Custom/` makes it appear under a "Custom" group. Using `Hidden/` would hide it from the dropdown entirely (Unity reserves that prefix for internal shaders).

---

## What is `ColorToneRendererFeature`?

`ScriptableRendererFeature` is a URP base class that lets you inject custom rendering steps into the pipeline. When you add `ColorToneRendererFeature` to `Renderer2D.asset`, URP calls two methods on it every frame:

| Method | When called | What it does |
|---|---|---|
| `Create()` | Once at startup | Creates the render pass object |
| `AddRenderPasses()` | Every frame, before rendering | Pushes current color settings into the material, then tells URP to enqueue the pass |

**Why can you choose it in the Renderer2D asset Inspector?**

Unity uses **reflection** to scan all loaded assemblies for classes that inherit from `ScriptableRendererFeature`. Any class it finds automatically appears in the "Add Renderer Feature" dropdown — no registration needed. Since `ColorToneRendererFeature` inherits from it, Unity finds it and lists it automatically.

Once added to the asset, URP creates one instance of it and keeps it alive for the whole session. That instance is what `ColorToneFilter.cs` finds at runtime via `TryGetRendererFeature<ColorToneRendererFeature>()`.

---

## How `ColorToneFilter.cs` Controls Everything

The MonoBehaviour is the only thing you interact with in the scene. Here is the data flow every frame:

```
Inspector sliders (toneColor, intensity, saturation, …)
    ↓  [ColorToneFilter.Update()]
m_Feature.settings = new ColorToneSettings { … }
    ↓  [ColorToneRendererFeature.AddRenderPasses() — called by URP]
material.SetColor("_ToneColor", settings.toneColor)
material.SetFloat("_Intensity",  settings.intensity)
    …
    ↓  [ColorTonePass.RecordRenderGraph() — URP builds the frame graph]
BlitMaterialParameters(src, dest, material, 0)
renderGraph.AddBlitPass(…)
    ↓  [GPU executes the graph]
ColorTone.shader Frag() runs on every pixel
    ↓
Tinted frame appears on screen
```

**Finding the feature at runtime:**
`ColorToneFilter` does not hold a direct reference to the renderer feature in the Inspector. Instead, `OnEnable` walks through `UniversalRenderPipelineAsset.rendererDataList` and calls `TryGetRendererFeature<ColorToneRendererFeature>()` on each renderer data until it finds a match. This means the MonoBehaviour works on any scene without any extra wiring — as long as the feature exists in the renderer asset.

**`[ExecuteAlways]`:**
This attribute makes Unity call `Update()` even in Edit mode (not just Play mode). Since URP also renders in Edit mode, the tint appears immediately when you drag a slider in the Inspector — no need to press Play.

---

## The Render Pass — What Happens Inside URP

Each frame the render pass does a **ping-pong blit**:

```
Step 1:  activeColorTexture  ──copy──►  _ColorToneSrc  (temp RT)
Step 2:  _ColorToneSrc  ──shader──►  activeColorTexture
```

Why two steps instead of one? GPU hardware (especially on mobile — Metal on iOS, Vulkan on Android) **cannot read from and write to the same texture in the same pass**. The GPU works on tiles of pixels in parallel; if it tried to read what it hadn't finished writing, the results would be undefined. The copy step creates a clean source snapshot so the shader can safely read from it while writing to the destination.

`requiresIntermediateTexture = true` tells URP to allocate an off-screen render target instead of rendering directly to the backbuffer. Without this, `resources.isActiveTargetBackBuffer` would be `true` and the pass would abort early (you can't copy from the backbuffer — it's write-only).

---

## Why Screen Space Overlay UI Is Not Affected

Unity has three canvas render modes:

| Mode | How it renders | Affected by blit? |
|---|---|---|
| **Screen Space - Camera** | Renders through the camera as part of the camera's frame | ✅ Yes |
| **World Space** | Renders as 3D geometry in the world | ✅ Yes |
| **Screen Space - Overlay** | Rendered by Unity's UI system directly onto the final backbuffer, after the camera is done | ❌ No |

The render pass injects at `AfterRenderingPostProcessing` — this happens after all camera-based drawing is complete, but **before** Unity composites the Screen Space Overlay canvas onto the backbuffer. The sequence looks like this:

```
Camera renders everything (including SS-Camera UI)
    ↓
Post-processing runs
    ↓
ColorTone blit runs  ◄── our pass is here
    ↓
Screen Space Overlay UI is drawn directly to the backbuffer  ◄── after us
    ↓
Frame presented to screen
```

The Screen Space Overlay canvas never goes through the camera's render texture — it bypasses the entire pipeline and writes directly to the final output. Our blit has no way to intercept it.

**The Overlay Fallback:**
The `useOverlayFallback` option on `ColorToneFilter` works around this by creating a Canvas (also Screen Space Overlay, but at sorting order 32767 — the maximum) with a transparent colored Image on top of all your UI. It's not a true multiplicative filter (it's additive blending), but it approximates the tint at zero GPU cost. Enable it if your UI needs to be tinted too.

**The clean fix:**
Change your main UI root canvas from Screen Space Overlay to **Screen Space - Camera**, assign the Main Camera to it. The UI then renders through the camera and gets caught by the blit naturally.

---

## Files Summary

| File | Type | Role |
|---|---|---|
| `Assets/Shaders/ColorTone.shader` | HLSL Shader | GPU program — the color math |
| `Assets/Settings/Renderer2D.asset` | URP Renderer Data | Pipeline config — holds the ColorToneRendererFeature instance |
| `Assets/Unity/Script/Shared/ColorToneFilter.cs` | C# (3 classes) | Everything else — feature, pass, and MonoBehaviour controller |
| `ColorToneMaterial` (you create this) | Unity Material | Bridge between C# and the shader — stores parameter values |
