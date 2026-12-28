# HDRP settings (Stage 1)

The HDRP package (`com.unity.render-pipelines.high-definition` 17.7.0,
for Unity 6000.7.0f1) is wired in `Packages/manifest.json`.

The `HDRenderPipelineAsset` / `HDRenderPipelineGlobalSettings` assets must
be generated once by the Editor (they contain hundreds of serialized
fields tied to the exact editor build) and then committed:

1. Open the project in Unity Hub with editor **6000.7.0f1**.
2. `Window > Rendering > High Definition RP > HDRP Wizard` -> initialize.
3. `Project Settings > Graphics`: set Scriptable Render Pipeline Settings
   to the generated HDRP asset; `Quality`: assign the same asset to the
   Ultra/High tiers you ship.
4. (Editor only, if missing) `Window > Rendering > High Definition RP >
   HDRP Global Settings > Create / Setup`.
5. Commit the generated `*.asset` files in this folder - do not hand-edit
   them afterwards.

Until that one-time setup is committed, any CI player is only a smoke build,
not a finished photorealistic HDRP scene. After setup, enable in the HDRP
asset: Camera-Relative Rendering, Physically Based Sky, volumetric clouds,
SSR/ray-traced reflections as appropriate, Physical Light Units, and
ACES tonemapping + Bloom + Lens Flare in the default volume profile.
