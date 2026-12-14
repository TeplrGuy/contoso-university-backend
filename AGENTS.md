# Contoso University Backend agent and review guidance

## Scope

This repository contains the independently buildable Contoso University API,
database scripts, startup and contract tests, and package-integrity checks.
Azure Boards is authoritative for requirements. Link pull requests to the
applicable `AB#` work item. Azure Pipelines owns application CI/CD; GitHub
Actions is limited to approved repository automation.

## Review priorities

Review changed behavior and adjacent code. Report only specific,
high-confidence, actionable findings with a path, impact, and verification
step. Prioritize:

1. Authentication or authorization bypass, fail-open startup behavior, and
   excessive identity or database permissions.
2. SQL/command injection, unsafe deserialization, path traversal, request
   forgery, exposed secrets, and sensitive data in logs or responses.
3. API or database compatibility breaks, unsafe schema changes, missing
   rollback, and non-idempotent migration behavior.
4. Error handling, cancellation, concurrency, resource lifetime, input
   validation, pagination, and unbounded query defects.
5. Missing negative-path, startup, contract, migration, and package-integrity
   tests or tests that do not exercise changed behavior.
6. Concrete performance regressions such as N+1 queries, repeated remote
   calls, blocking I/O, unbounded result sets, or avoidable allocations.

Avoid style-only comments, speculative findings without a reachable failure
mode, and duplicates of existing CodeQL, dependency, test, or review results.

## Required evidence

Before recommending approval, verify the exact pull-request head has:

- Linked Azure Boards acceptance criteria.
- Passing locked restore, format, build, startup/unit/contract, database, and
  package-integrity checks in Azure Pipelines.
- Passing CodeQL and applicable dependency/secret checks.
- Backward-compatibility and rollback evidence for API/schema changes.
- Every high-confidence AI or security finding resolved or explicitly
  dispositioned with evidence.
- At least one independent human approval. AI review is advisory and never
  supplies this approval.

Do not treat an agent summary or confidence statement as test evidence.

## Constraints

- Preserve API and data compatibility unless the work item explicitly
  authorizes a breaking change and migration plan.
- Keep secrets, credentials, connection strings, and customer data out of
  code, tests, prompts, logs, and fixtures.
- Preserve lock files and deterministic restore; do not bypass package audit.
- Do not weaken tests, startup guards, security checks, branch rules, or
  reviewer requirements to obtain a green result.
- Do not add a competing application deployment workflow to GitHub Actions.
- Agents and reviewers must not approve, merge, deploy, or bypass policies.

## Review output

List blocking correctness/security findings first, then non-blocking
improvements, followed by the evidence needed to close each finding. If no
material defect is found, say so without claiming the PR is safe to merge
until all required checks and independent approval are complete.

