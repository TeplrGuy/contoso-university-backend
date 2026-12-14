# Proposed backend agentic task-to-PR demonstration

This guide proposes a bounded task-to-PR workflow for approved University API
issues. The workflow source and compiled lock file are not included in this
repository, so the demonstration cannot currently be dispatched.

In the proposed workflow, a maintainer would dispatch **Contoso University
Backend Task to PR** from protected `main` with one issue number. The coding
agent would reuse existing code before adding code, run repository tests, and
open a draft PR. It would not be permitted to merge, approve, change Azure Boards,
deploy, or modify workflow and pipeline controls.

The proposed confidence model uses independent layers:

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

Before any demonstration, the workflow would need to be implemented and compiled,
then trialed on a low-risk issue with required checks and human approval enabled.
