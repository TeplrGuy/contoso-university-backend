# Backend agentic task-to-PR demonstration

This repository uses a bounded task-to-PR workflow for approved University API
issues. A maintainer dispatches **Contoso University Backend Task to PR** from
protected `main` with one issue number. The coding agent reuses existing code
before adding code, runs repository tests, and opens a draft PR. It cannot merge,
approve, change Azure Boards, deploy, or modify workflow and pipeline controls.

Confidence comes from independent layers:

1. The issue and `AB#` reference define scope and acceptance criteria.
2. The coding agent explains its minimality and reuse decisions.
3. Azure Pipelines builds and tests the actual candidate.
4. The repository PR-review agent reads the diff with surrounding code and
   reports a small number of actionable findings.
5. Code and dependency scanning provide separate security signals when enabled.
6. A human reviewer owns the final decision and merge.

The pattern adapts two useful ideas without importing either tool: task-to-PR
automation should stop at a reviewed draft PR, and AI review should verify and
prioritize findings rather than equating a clean report with safe code. It does
not copy third-party prompts, images, or proprietary services.

Before the demo, set repository variable `CONTOSO_AGENTIC_ENABLED=true`, confirm
the locked workflow compiles, and trial the workflow on a low-risk issue. Keep
required checks and human approval enabled.
