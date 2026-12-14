---
name: Contoso University Backend Test Improver
description: Propose one draft pull request for a University API startup regression test.
on:
  workflow_dispatch:
  roles: [admin, maintain]
  reaction: none
  status-comment: false
if: vars.CONTOSO_AGENTIC_ENABLED == 'true' && github.ref == 'refs/heads/main'
permissions:
  contents: read
  pull-requests: read
  copilot-requests: write
checkout:
  ref: ${{ github.event.repository.default_branch }}
engine:
  id: copilot
  args: ["--assisted-approval"]
timeout-minutes: 15
max-turns: 12
max-ai-credits: 8
network: {}
steps:
  - uses: actions/setup-dotnet@2016bd2012dba4e32de620c46fe006a3ac9f0602 # v5.0.1
    with:
      dotnet-version: '10.0.405'
  - run: dotnet build src/ContosoUniversity.API/ContosoUniversity.API.csproj -c Release
tools:
  bash: ["git diff", "git status --short", "pwsh -NoLogo -NoProfile -File tests/startup-guards.ps1"]
  edit:
  github:
    mode: local
    toolsets: [pull_requests]
safe-outputs:
  staged: false
  create-issue: false
  report-issues: false
  report-failure-as-issue: false
  report-failed-jobs: false
  report-incomplete:
    create-issue: false
  threat-detection:
    report-as-issue: false
  create-pull-request:
    draft: true
    max: 1
    base-branch: main
    stacked: false
    allowed-files: [tests/startup-guards.ps1]
    protected-files: blocked
    max-patch-files: 1
    max-patch-size: 16
    fallback-as-issue: false
    auto-close-issue: false
---

# Propose one University API regression test

Read `tests/startup-guards.ps1` once. Add one missing startup rejection case
in that file only, using the trusted build and synthetic values. Do not change
existing assertions, search PRs, probe tools, or connect to SQL or a shared
environment. If no useful new case is clear, call `noop` and stop.

Check scope with one `git diff` call. Then run exactly
`pwsh -NoLogo -NoProfile -File tests/startup-guards.ps1` once as a separate call.
Only after it passes, run these standalone commands in order:

1. `git checkout -b test/startup-guard-regression`
2. `git add -- tests/startup-guards.ps1`
3. `git commit -m "Add startup guard regression coverage"`

If a command fails or is denied, call `report_incomplete` and stop. Do not
chain, redirect, retry, or substitute commands. Immediately after the commit,
call `create_pull_request` once with branch `test/startup-guard-regression`,
a title, and a body naming the exact validation command, its observed result
(not independent test evidence), and any already-known `AB#` reference. Then
stop. The safe-output publisher owns the remote branch and draft PR; never
push, change Azure Boards, approve, or merge.
