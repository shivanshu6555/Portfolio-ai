# PortfolioAi — Full-Stack AI Portfolio Builder (.NET + Angular + Astro + RAG + MCP)

End-to-end AI portfolio builder built to showcase **LLM orchestration, RAG blueprints, MCP servers, AI guardrails, grounding verification, token metering, entitlement gating, and minimal-token static rendering**.

> **Why minimal LLM tokens?** The LLM never generates HTML/CSS/JS. It emits a compact `PortfolioSpec` JSON (~1.2k–2.8k tokens). Pre-built **Astro + Tailwind CSS** themes compile that JSON into **zero-JS static HTML/CSS** — switching themes costs **0 LLM tokens** and builds in ~1.5 seconds.

---

## Project Layout

| Path | Description |
| :--- | :--- |
| `src/PortfolioAi.Contracts` | Shared DTOs, `PortfolioSpec` schema, deterministic `MandatoryChecklistEvaluator` (0 LLM tokens) |
| `src/PortfolioAi.Mcp.ThemeRegistry` | Standalone C# **MCP Server** (`ModelContextProtocol` SDK, stdio) exposing theme & validation tools |
| `src/PortfolioAi.AiPipeline` | Input/Output guardrails, PDF/DOCX extraction, RAG seed & store, `MeteringChatClient`, entitlements, orchestrator |
| `src/PortfolioAi.Infrastructure` | PostgreSQL + `pgvector` EF Core persistence (`rag_chunks`, `llm_usage_ledger`, `portfolio_sessions`) |
| `src/PortfolioAi.Api` | ASP.NET Core Minimal API (`http://localhost:5080`) with Astro live preview build & ZIP export |
| `apps/portfolio-renderer` | **Astro 5 + Tailwind CSS v4** static renderer (`minimal` and `tech-loaded` themes, 0 client JS) |
| `apps/web` | **Angular 19 + Signals + Tailwind CSS v4** Builder Studio (`http://localhost:4200`) |
| `tests/PortfolioAi.Tests` | xUnit tests for gap detection, prompt-injection firewall, PII masking, grounding, and entitlements |
| `start-local.ps1` | One-command Windows PowerShell launcher |

---

## Step-by-Step Guide to Run Locally

### Prerequisites
- **.NET 9 SDK** (or update `<TargetFramework>` in `Directory.Build.props` to `net10.0` once .NET 10 SDK is installed)
- **Node.js 22+** & `npm`
- *(Optional, for real local LLM + vector DB)* **Docker Desktop** + **Ollama**

---

### Option A: Instant Local Run (Zero Docker / Zero Ollama — Works Right Now!)

This runs the **entire working stack** (Angular Studio + .NET API + Guardrails + Gap Check + RAG + Astro Live Preview + ZIP Download + Token Ledger) using the deterministic `OfflineDemo` chat client and in-memory store.

#### Quickest Way (One Command)
From `C:\Users\HITECH COMPUTERS\.gemini\antigravity\scratch\portfolio-ai`:
```powershell
powershell -ExecutionPolicy Bypass -File .\start-local.ps1
```
This opens two terminal windows:
- **Backend API:** `http://localhost:5080`
- **Angular Studio:** `http://localhost:4200` (auto-opens in your browser)

#### Manual Way (Two Terminals)
- **Terminal 1 — Start .NET API:**
  ```powershell
  dotnet run --project src/PortfolioAi.Api --launch-profile http
  ```
- **Terminal 2 — Start Angular Studio:**
  ```powershell
  cd apps/web
  npx ng serve --port 4200 --open
  ```

#### First-Time Dependency Setup (only needed on a fresh clone)
```powershell
dotnet restore --configfile NuGet.Config
cd apps/portfolio-renderer && npm install && cd ../..
cd apps/web && npm install && cd ../..
```

---

### Option B: Full Free Local AI Stack (Ollama + PostgreSQL `pgvector`)

Once you want real LLM extraction/generation and cosine-distance vector search in PostgreSQL:

1. **Start PostgreSQL (`pgvector`) + Ollama with Docker Compose:**
   ```powershell
   docker compose up -d
   ```
2. **Pull the free local chat & embedding models:**
   ```powershell
   docker exec -it portfolio-ai-ollama ollama pull llama3.2:3b
   docker exec -it portfolio-ai-ollama ollama pull nomic-embed-text
   ```
3. **Launch the full app connected to Ollama + Postgres:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\start-local.ps1 -Mode OllamaPostgres
   ```
   *(On startup, `PortfolioAi.Api` automatically creates tables, enables the `pgvector` extension, and embeds + seeds the curated RAG blueprint chunks into `rag_chunks`!)*

---

### What to Try Inside the Studio (`http://localhost:4200`)
1. **Full Resume Flow:** Click **Load Full .NET + AI Resume** → **Analyze Resume** → **Generate & Build Live Portfolio**. Inspect the real zero-JS Astro static preview inside the iframe!
2. **Gap-Detection Flow:** Click **Test Sparse Resume (Gap Check)** → notice how Step 2 blocks the build and asks ONLY for the missing mandatory fields (Bio, Contact, Experience).
3. **Prompt-Injection Defense:** Click **Test Prompt-Injection Attack** → Step 2 shows **BLOCKED** with the risk score and triggered security flags.
4. **0-Token Theme & Accent Switch:** In Step 3, toggle between **Minimal** and **Tech-Loaded** (or click accent swatches like `emerald`, `indigo`, `violet`, `lime`). Notice the **LLM token counter stays unchanged**!
5. **Entitlement / Billing Simulation:** Click **FREE PLAN** ↔ **★ PRO DEMO** in the top navbar to test Pro theme gating (`Colorful` / `Editorial`).
6. **Low-Token Micro-Edit & Export:** Enter a new headline under **Quick Edit (JSON Patch)**, then click **Download Static HTML/CSS (.zip)** to grab your deployable portfolio.

---

### Run Tests & Standalone MCP Server
```powershell
# Run .NET unit & pipeline tests
dotnet test

# Inspect the standalone ThemeRegistry MCP Server in MCP Inspector
npx @modelcontextprotocol/inspector dotnet run --project src/PortfolioAi.Mcp.ThemeRegistry

# Manually build a portfolio from any PortfolioSpec JSON
cd apps/portfolio-renderer
node scripts/build-from-spec.mjs --spec ./data/sample-spec.json --theme minimal --accent emerald --out ./dist-minimal
```
