# Contributing to Smart Money Concepts

Thank you for your interest in contributing! Here's everything you need to get started.

## Table of Contents

- [Reporting Bugs](#reporting-bugs)
- [Requesting Features](#requesting-features)
- [Development Setup](#development-setup)
- [Submitting a Pull Request](#submitting-a-pull-request)
- [Code Style](#code-style)
- [Commit Messages](#commit-messages)

---

## Reporting Bugs

Before opening an issue, please:

1. **Search existing issues** to avoid duplicates.
2. Confirm the bug occurs with a fresh Quantower restart and default settings.
3. Verify whether your data feed provides Volume Analysis / footprint data (required for Swing Profile, POC, LVN, and Delta metrics).

When opening an issue, include:

- Quantower version (e.g., `v1.146.18`)
- .NET SDK version (`dotnet --version`)
- Indicator parameter settings
- Steps to reproduce
- Actual vs. expected behavior
- Relevant Quantower log lines or stack traces

---

## Requesting Features

Open a **Feature Request** issue and describe:

- The problem you're trying to solve
- The proposed solution
- Alternatives you have considered

---

## Development Setup

### Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | 10.0 |
| Quantower | v1.146.18+ |
| Visual Studio 2022 / VS Code | Latest |

### Clone & Build

```powershell
git clone https://github.com/myneace/Smart-Money-Concepts-Indicator.git
cd Smart-Money-Concepts-Indicator
dotnet build SmartMoneyConcepts\SmartMoneyConcepts.csproj --configuration Debug
```

> [!IMPORTANT]
> The project references `TradingPlatform.BusinessLayer.dll` from your local Quantower installation.
> If Quantower is not installed at `C:\Quantower\`, update the `HintPath` in [`SmartMoneyConcepts.csproj`](SmartMoneyConcepts/SmartMoneyConcepts.csproj).

---

## Submitting a Pull Request

1. Fork the repository and create a branch from `master`:
   ```powershell
   git checkout -b feat/my-feature
   ```
2. Make your changes.
3. Ensure the project builds without errors:
   ```powershell
   dotnet build SmartMoneyConcepts\SmartMoneyConcepts.csproj --configuration Release
   ```
4. Test the indicator in Quantower on a live or historical chart with Volume Analysis enabled.
5. Push your branch and open a Pull Request against `master`.

Please describe **what** you changed and **why** in the PR description.

---

## Code Style

- Follow the existing C# style in the codebase (`file-scoped` namespaces, nullable enabled).
- Keep partial classes in their appropriate `SMC/*.cs` file (`.Core.cs`, `.MarketStructure.cs`, `.OrderBlocks.cs`, `.FairValueGaps.cs`, `.VolumeProfile.cs`, `.PsarZigZag.cs`, `.Drawing.cs`, `.Helpers.cs`).
- Keep `SaveState`/`LoadState` and `CommitCollections`/`RollbackCollections` in sync whenever adding new stateful fields or zone collections.
- Avoid unnecessary heap allocations inside `OnPaintChart`.
- Document public and `internal` members with XML doc comments.

---

## Commit Messages

Use [Conventional Commits](https://www.conventionalcommits.org/):

```
feat: add session-filtered volume profile metrics
fix: prevent Y-axis compression from off-screen zones
perf: cache swing volume profiles by pivot timestamps
docs: update README with LVN KDE parameters
refactor: rename Indicator3 to SmartMoneyConcepts
```
