<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/img/banner-dark.png">
    <img src="docs/img/banner-light.png" alt="My Fixed Tick" width="100%">
  </picture>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Unity-6.7-29A19C?logo=unity" alt="Unity 6.7">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/mygamedevtools/fixed-input?color=29A19C" alt="License"></a>
  <a href="https://github.com/mygamedevtools/fixed-input/releases/latest"><img src="https://img.shields.io/github/v/release/mygamedevtools/fixed-input?color=29A19C&amp;sort=semver" alt="Latest release"></a>
  <a href="https://openupm.com/packages/com.mygamedevtools.fixed-input/"><img src="https://img.shields.io/npm/v/com.mygamedevtools.fixed-input?label=OpenUPM&amp;registry_uri=https%3A%2F%2Fpackage.openupm.com&amp;color=29A19C" alt="OpenUPM version"></a>
</p>

<p align="center">
  <a href="https://codecov.io/github/mygamedevtools/fixed-input"><img src="https://codecov.io/github/mygamedevtools/fixed-input/branch/main/graph/badge.svg" alt="Coverage"></a>
  <a href="https://github.com/mygamedevtools/fixed-input/actions/workflows/test.yml"><img src="https://github.com/mygamedevtools/fixed-input/actions/workflows/test.yml/badge.svg" alt="Tests"></a>
  <a href="https://github.com/mygamedevtools/fixed-input/actions/workflows/release.yml"><img src="https://github.com/mygamedevtools/fixed-input/actions/workflows/release.yml/badge.svg" alt="Release"></a>
  <a href="https://github.com/semantic-release/semantic-release"><img src="https://img.shields.io/badge/semantic--release-angular-e10079?logo=semantic-release" alt="semantic-release"></a>
</p>

## ⚡ Overview

**My Fixed Tick** is a Unity package for a **deterministic fixed-step tick** and a **one-shot input intent** bound to a single step. It supports Unity 6.0 and newer, and is tested on the 6.0, 6.3 and 6.7 LTS releases. In a quick example:

```cs
// A writer, wherever input comes from.
input.Attack.Set(MyFixedTick.Current);

// A reader, later in the same step.
if (input.Attack.TryConsume(tick))
    Attack();
```

Instead of:

```cs
bool _attackPressed;

void Update()
{
    if (Keyboard.current.jKey.wasPressedThisFrame)
        _attackPressed = true;
}

void FixedUpdate()
{
    if (_attackPressed)
    {
        _attackPressed = false;
        Attack();
    }
}
```

That flag stays set until something clears it, so a paused or reloaded game delivers a stale press, a second reader never sees it, and the whole thing depends on a script execution order nobody wrote down. An intent is valid for exactly one fixed simulation step and expires by arithmetic: nothing clears it, nothing can consume it twice, and nothing goes stale.

The point is the input surface between writers and readers. Put a project's input vocabulary in a plain type, have every reader read only that, and a character driven by a keyboard and the same character driven by a script run the identical code. Every mechanic written for a player works for an agent the day it ships, because there is no second path to drift out of sync.

## 🚀 Features

- **One-Shot Input Intents**: `FixedInputEvent` is valid for one fixed step, with a peek/consume split and per-read buffering windows. Two unmanaged fields, so it works as an `IComponentData` and from Burst-compiled code.
- **A Tick That Installs Itself**: The default source installs into the `PlayerLoop` at the end of the fixed phase, so it needs no scene object and no script execution order, and physics callbacks observe the step they are actually in.
- **Swappable Clocks**: `ITickSource` is an interface, so a project can run off a clock it already owns.
- **Diagnostics That Name The Problem**: Development builds report an input nobody ever consumes and two writers that fought over one field, instead of a character that mysteriously ignores input.
- **Optional Entities Support**: Compiled only when the Entities package is present.
- **A Sample To Learn From**: One character driven by a keyboard and by a scripted agent through the same input surface, in a MonoBehaviour scene and an Entities scene, with an overlay that shows every intent step by step and lets you cap the frame rate and scale time, so you can prove frame independence rather than assume it.

## 📦 Installation

You can install the package via **[OpenUPM](https://openupm.com/packages/com.mygamedevtools.fixed-input)**, **Tarball**, **Unity Package**, or **Git**. It needs Unity 6000.0 or newer, and no other packages.
Check the full installation guide in the [documentation](https://fixed-input.mygamedevtools.com/docs/getting-started/installation).

#### OpenUPM (UPM Signed)

* Open `Edit/Project Settings/Package Manager`.
* Add a new **Scoped Registry** (or edit the existing _OpenUPM_ entry):
    ```
    Name: Open UPM
    URL: https://package.openupm.com
    Scope(s): com.mygamedevtools
    ```
* Click `Apply`.
* Open `Window/Package Manager`.
* In the left column, select `Open UPM` inside `My Registries`.
* Select `My Fixed Tick` under `My GameDev Tools`.
* Click `Install`.

#### Tarball (UPM Signed)

1. Choose the [release](https://github.com/mygamedevtools/fixed-input/releases) you want to install and download the `com.mygamedevtools.fixed-input-<release>.tgz` asset.
2. Open `Window/Package Manager`.
3. Click <kbd>+</kbd>.
4. Select `Install package from tarball...`.
5. Select the `com.mygamedevtools.fixed-input-<release>.tgz` file you downloaded.

#### Unity Package (Unsigned)

Download the `com.mygamedevtools.fixed-input.unitypackage` asset from a release that includes it, then open it in Unity or use `Assets > Import Package > Custom Package`. It installs as an embedded package under `Packages/com.mygamedevtools.fixed-input`. Samples remain optional in Package Manager. This archive is unsigned; use the signed UPM tarball if you need a signed download.

#### Git (UPM Unsigned)

1. Open `Window/Package Manager`.
2. Click <kbd>+</kbd>.
3. Select `Install package from git URL...`.
4. Paste `https://github.com/mygamedevtools/fixed-input.git#upm` into url.
5. Click `Add`.

To pin a version, use its tag instead of the branch, e.g. `https://github.com/mygamedevtools/fixed-input.git#upm/1.0.0`.

> [!IMPORTANT]
> Unity 6.7 only accepts packages from Unity, the Asset Store and your own organizations by default, so the Package Manager window blocks the OpenUPM and tarball installs above, even though both are signed. To allow it, open the `Package Manager` page of the project settings, enable `Advanced` under `Security`, set `Allow packages that have` to `Valid Signatures`, and click `Apply`.

> [!NOTE]
> The sample, including its 3D Game Kit art, is not imported with the package. Import **Input Surface Reference** from the package's `Samples` tab in the Package Manager when you want it.

## 📚 Documentation

The detailed documentation, including usage guides, the input surface contract, tick sources, latency, diagnostics, Entities support and a walkthrough of the sample, is available in the [official documentation](https://fixed-input.mygamedevtools.com/).

Start with [Basic Usage](https://fixed-input.mygamedevtools.com/docs/getting-started/basic-usage) for a full surface, writer and reader, or [The Input Surface](https://fixed-input.mygamedevtools.com/docs/advanced-usage/input-surface) for the six rules that make a surface swappable.

## 🤝 Contributing

We welcome contributions! Please check our [contribution guidelines](./CONTRIBUTING.md).

The documentation site lives on the [`docs`](https://github.com/mygamedevtools/fixed-input/tree/docs) branch, so open documentation pull requests against it rather than `main`.

## 📄 License

This project is licensed under the [MIT License](./LICENSE).

The sample's character and environment art is from Unity's 3D Game Kit and is licensed separately, under the Unity Companion License. See [3D Game Kit License.md](<Packages/com.mygamedevtools.fixed-input/Samples/InputSurfaceReference/3D Game Kit License.md>) and [Third Party Notices.md](<Packages/com.mygamedevtools.fixed-input/Third Party Notices.md>).
