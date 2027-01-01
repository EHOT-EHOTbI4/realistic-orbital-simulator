#!/usr/bin/env python3
"""Dependency-free static checks for the Unity project skeleton.

This is intentionally not a replacement for opening the project in Unity.
It catches missing skeleton files, version drift, missing build-scene wiring,
and accidental credential patterns before a licensed Unity run is attempted.
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXPECTED_UNITY = "6000.7.0f1"
EXPECTED_HDRP = "17.7.0"

errors: list[str] = []


def require(condition: bool, message: str) -> None:
    if not condition:
        errors.append(message)


def read(relative: str) -> str:
    path = ROOT / relative
    require(path.is_file(), f"missing required file: {relative}")
    return path.read_text(encoding="utf-8") if path.is_file() else ""


manifest_text = read("Packages/manifest.json")
try:
    manifest = json.loads(manifest_text)
    dependencies = manifest["dependencies"]
    require(
        dependencies.get("com.unity.render-pipelines.high-definition") == EXPECTED_HDRP,
        f"HDRP must be pinned to {EXPECTED_HDRP}",
    )
    require(
        dependencies.get("com.unity.inputsystem") == "6.7.0",
        "Input System must use the Unity 6.7 package version",
    )
    require(
        dependencies.get("com.unity.timeline") == "6.7.0",
        "Timeline must use the Unity 6.7 package version",
    )
    for obsolete_module in (
        "com.unity.modules.physx",
        "com.unity.modules.vr",
    ):
        require(
            obsolete_module not in dependencies,
            f"{obsolete_module} is not available in Unity 6.7 and must be removed",
        )
except (json.JSONDecodeError, KeyError, TypeError) as exc:
    errors.append(f"invalid Packages/manifest.json: {exc}")

project_version = read("ProjectSettings/ProjectVersion.txt")
require(
    f"m_EditorVersion: {EXPECTED_UNITY}" in project_version,
    f"ProjectVersion.txt must select {EXPECTED_UNITY}",
)

project_settings = read("ProjectSettings/ProjectSettings.asset")
require(
    any(
        line.strip() in {"activeInputHandler: 0", "activeInputHandler: 1", "activeInputHandler: 2"}
        for line in project_settings.splitlines()
    ),
    "ProjectSettings.asset must explicitly select a valid activeInputHandler (0, 1, or 2)",
)

for relative in (
    "Assets/_Project/Scenes/LaunchScene.unity",
    "Assets/_Project/Editor/BuildScript.cs",
    "Assets/_Project/Scripts/Core/DoubleVector3.cs",
    "Assets/_Project/Scripts/Core/FlightEnvironment.cs",
    "Assets/_Project/Scripts/Core/TrajectoryPrediction.cs",
    "Assets/_Project/Scripts/Core/DoubleQuaternion.cs",
    "Assets/_Project/Scripts/Core/RocketAttitudeState.cs",
    "Assets/_Project/Scripts/Core/RocketAttitudeController.cs",
    "Assets/_Project/Scripts/Core/SASController.cs",
    "Assets/_Project/Scripts/Core/EngineModel.cs",
    "Assets/_Project/Scripts/Core/RocketPart.cs",
    "Assets/_Project/Scripts/Core/RocketAssembly.cs",
    "Assets/_Project/Scripts/Core/StageSeparationController.cs",
    "Assets/_Project/Scripts/Core/ManeuverNode.cs",
    "Assets/_Project/Scripts/Core/ManeuverPlanner.cs",
    "Assets/_Project/Scripts/Core/ManeuverExecutor.cs",
    "Assets/_Project/Scripts/Core/TrajectoryRenderer.cs",
    "Assets/_Project/Scripts/Core/FloatingOrigin.cs",
    "Assets/_Project/Scripts/Core/TimeController.cs",
    "Assets/_Project/Scripts/Core/OrbitalFlightModel.cs",
    "Assets/_Project/Scripts/Core/OrbitalGame.cs",
    "Assets/_Project/Scripts/Core/GameBootstrap.cs",
    "Assets/_Project/Scripts/Core/RocketFlightState.cs",
    "Assets/_Project/Scripts/Core/GameplaySession.cs",
    "Assets/_Project/Scripts/Core/RocketGameplay.cs",
    "Assets/_Project/Scripts/Core/ScreenshotCapture.cs",
    "Assets/_Project/Tests/EditMode/SmokeTests.cs",
    "Assets/_Project/Tests/EditMode/PhysicsFoundationTests.cs",
    "Assets/_Project/Tests/EditMode/AttitudeAndAssemblyTests.cs",
    "Assets/_Project/Tests/EditMode/RocketGameplayStateTests.cs",
    "Assets/_Project/Tests/PlayMode/OrbitalGameTests.cs",
    "Assets/_Project/Tests/PlayMode/RocketGameplayTests.cs",
    ".github/workflows/build.yml",
    ".github/workflows/screenshots.yml",
    ".gitignore",
    ".gitattributes",
):
    read(relative)

build_settings = read("ProjectSettings/EditorBuildSettings.asset")
require(
    "Assets/_Project/Scenes/LaunchScene.unity" in build_settings,
    "LaunchScene is not enabled in EditorBuildSettings.asset",
)

build_script = read("Assets/_Project/Editor/BuildScript.cs")
require(
    "EditorApplication.Exit(1)" in build_script,
    "BuildScript must return a non-zero editor exit code on failure",
)
require(
    "ScriptingImplementation.Mono2x" in build_script,
    "BuildScript must select the Mono backend used by the Windows CI image",
)

workflow = read(".github/workflows/build.yml")
for required_text in (
    "game-ci/unity-test-runner@v4.4.1",
    "game-ci/unity-builder@v6.0.1",
    "ubuntu-6000.7.0f1-base-4.0.0",
    "ubuntu-6000.7.0f1-windows-mono-4.0.0",
    "GAME_CI_COVERAGE_ENABLED: 'false'",
    "cliVersion: v0.1.86",
    "testMode: all",
    "softprops/action-gh-release@v2",
):
    require(required_text in workflow, f"workflow is missing: {required_text}")
require(
    "coverageEnabled: false" not in workflow,
    "Do not use coverageEnabled:false with unity-test-runner v4.4.1; use GAME_CI_COVERAGE_ENABLED",
)
require(
    not re.search(r"(?m)^\s*GAME_CI_CLI_VERSION\s*:", workflow),
    "Do not set GAME_CI_CLI_VERSION in the environment; pin cliVersion in the step instead",
)

screenshots_workflow = read(".github/workflows/screenshots.yml")
for required_text in (
    "game-ci/unity-builder@v6.0.1",
    "ubuntu-6000.7.0f1-linux-il2cpp-4.0.0",
    "xvfb-run",
    "-screenshotMode",
    "-force-vulkan",
    "mesa-vulkan-drivers",
    "actions/upload-artifact@v4",
):
    require(
        required_text in screenshots_workflow,
        f"screenshots workflow is missing: {required_text}",
    )

ignore_rules = read(".gitignore")
for rule in (".env", ".env.*", "*.ulf", "*.pem", "Library/", "build/"):
    require(rule in ignore_rules, f".gitignore is missing rule: {rule}")

lfs_rules = read(".gitattributes")
for extension in ("*.fbx", "*.glb", "*.png", "*.exr", "*.wav"):
    require(
        f"{extension} filter=lfs" in lfs_rules,
        f"Git LFS rule is missing for {extension}",
    )

# Unity asset GUIDs are exactly 32 hexadecimal characters and must be unique.
guid_pattern = re.compile(r"(?m)^guid:\s*(\S+)\s*$")
seen_guids: dict[str, str] = {}
for path in (ROOT / "Assets").rglob("*.meta"):
    match = guid_pattern.search(path.read_text(encoding="utf-8"))
    relative = path.relative_to(ROOT).as_posix()
    require(match is not None, f"missing Unity GUID in {relative}")
    if match is None:
        continue
    guid = match.group(1)
    require(
        re.fullmatch(r"[0-9a-fA-F]{32}", guid) is not None,
        f"Unity GUID must contain exactly 32 hexadecimal characters: {relative}",
    )
    require(guid not in seen_guids, f"duplicate Unity GUID in {relative} and {seen_guids.get(guid, '')}")
    seen_guids[guid] = relative

# Scan text files, but never follow generated dependency/build directories or
# Git internals. The patterns are for accidental credential material, not for
# GitHub Actions' explicit `${{ secrets.* }}` references.
ignored_directories = {
    ".git", ".arena", ".cache", "Library", "Temp", "Obj", "build",
    "artifacts", "node_modules", ".venv",
}
credential_patterns = (
    re.compile(r"\bghp_[A-Za-z0-9]{20,}\b"),
    re.compile(r"\bgithub_pat_[A-Za-z0-9_]{20,}\b"),
)
for path in ROOT.rglob("*"):
    if not path.is_file() or any(part in ignored_directories for part in path.parts):
        continue
    try:
        text = path.read_text(encoding="utf-8")
    except (UnicodeDecodeError, OSError):
        continue
    relative = path.relative_to(ROOT).as_posix()
    for pattern in credential_patterns:
        if pattern.search(text):
            errors.append(f"possible credential material in {relative}")
            break

if errors:
    print("Static validation failed:", file=sys.stderr)
    for error in errors:
        print(f" - {error}", file=sys.stderr)
    sys.exit(1)

print("Static validation passed: Unity skeleton, CI pins, LFS rules, and secret hygiene.")
