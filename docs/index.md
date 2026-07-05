---
layout: default
title: Home
nav_order: 1
---

# AI Reproducibility

`aicr` is a reproducibility harness for LLM deployment testing. It drives multiple model deployments in parallel, runs a set of prompts a configurable number of times across each, and records cryptographically signed, hashed evidence for every response.

Built to support the [Clinical-AI Reproducibility Annex](https://github.com/Tauheed-Elahee/AI-Copyright-Reproducibility).

## What it does

- Authenticates with Microsoft Entra ID (`DefaultAzureCredential`) for Azure deployments, or an API key for OpenAI-compatible APIs.
- Sends fully parameterised request bodies assembled from `config/deployments.json`.
- Captures the **full raw JSON response** for every run to its own file under `output/<timestamp>/runs/`.
- Computes a **SHA-256 of the assistant message content** as the identity key — produces identity groups automatically across runs.
- Scores list tasks (exact matches, coverage, hallucinations, ordering accuracy) and title-recall tasks.
- Writes `manifest.json`, `manifest.csv`, `summary_counts.csv`, `summary_pct.csv`.

## Get started

[Download](getting-started/download) the desktop app or CLI binary and follow the [Your first project](getting-started/first-project) guide. Experiments can be configured, run, and analysed either from the command line or in the [desktop GUI](gui).

## Browse results

The [Results viewer](results-viewer) is hosted at [ai-copyright-reproducibility.tauheed-elahee.com/viewer/](https://ai-copyright-reproducibility.tauheed-elahee.com/viewer/).

## Sections

| Section | What's inside |
|---------|---------------|
| [Getting Started](getting-started) | Download binaries, build from source, run your first experiment |
| [Project layout](project-layout) | Directory structure, configuration files, and deployment modes |
| [Input](input) | `text.json`, `queries.json`, `prompts.json` — what to ask and who to ask it to |
| [Running](running) | CLI reference, helper scripts, and troubleshooting |
| [Desktop GUI](gui) | The `aicr-gui` desktop app — configure, run, and analyse experiments visually |
| [Output](output) | Output files, manifest columns, scoring algorithm, and interpreting results |
| [Results viewer](results-viewer) | Hosted Blazor viewer — load local or default manifests |
| [Methodology](methodology) | Hashing rationale, `system_fingerprint` drift, identity groups |
| [Glossary](glossary) | Definitions for every key term |
