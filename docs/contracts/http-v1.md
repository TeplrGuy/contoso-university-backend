# Contoso University Backend HTTP contract v1

This version describes the existing routes; `v1` is the document version, not
a URL prefix. Use the backend's loopback address as the base URL. JSON uses
camel-case field names. Identifiers are integers; date/time values are JSON
strings in ASP.NET Core's default ISO 8601 format. Isolated local Development
retains its unauthenticated loopback behavior. Explicit AzureDev requires a
tenant-bound frontend managed-identity bearer token and `University.Read`;
all writes are denied in AzureDev. See the [hosting/authentication contract](../dev-app-service.md).

## Resource routes

| Method and path | Success | Client errors |
|---|---|---|
| `GET /api/Students?page={page}` | `200` with a page of students | `400` for invalid page binding |
| `GET /api/Students/Search?name={prefix}` | `200` with matching students (including an empty array) | `400` if query binding fails |
| `GET /api/Instructors?page={page}` | `200` with a page of instructors | `400` for invalid page binding |
| `GET /api/Courses` | `200` with `{count, courses}` | — |
| `GET /api/Departments` | `200` with `{count, departments}` | — |
| `GET /api/{resource}/{id}` | `200` with the resource's read DTO | `400` for invalid ID binding; `404` for unknown ID |
| `POST /api/{resource}` | `201` with created entity JSON and a `Location` header | `400` for invalid body; `415` for unsupported content type |
| `PUT /api/{resource}/{id}` | `204` with no body | `400` for invalid binding/body or mismatched body ID; `404` for unknown ID; `415` for unsupported content type |
| `DELETE /api/{resource}/{id}` | `200` with deleted entity JSON | `400` for invalid ID binding; `404` for unknown ID |
| `GET /api/Courses/CancelarMatricula/{id}` | `200` with no body; retained no-op | `400` for invalid ID binding |
| `GET /api/Values` | `200` with five strings: the two legacy values and three unavailable markers | — |

`{resource}` is `Students`, `Instructors`, `Courses` or `Departments`.
Validation errors and binding failures use ASP.NET Core API-controller error
responses. Unexpected failures, including some database or relationship
failures, are not part of the client success contract and can yield `500`.
`/api/Values` does not return environment or SQL settings and does not check
database health.

### Paging and search

- Student and instructor list responses include `count` (total), `pages`
  (rounded up), `currentPage`, and respectively `students` or `instructors`.
  Results are sorted by ID, 50 per page. Page numbering starts at 1; omitted
  and non-positive values use page 1. A page beyond the result set has an empty
  collection.
- Student search uses SQL `LIKE` prefix matching on first or last name.
  Case and wildcard semantics are those of the SQL database. Search is not
  paged; its envelope still contains `count`, `pages` and `currentPage`, all
  zero even when `students` has matches. An omitted or empty `name` matches
  all students. A prefix with no matches yields `200` with `students: []`.
- Course and department lists are not paged; `count` is the collection size.

### Payloads

| Resource | Read DTO fields | Create/update fields |
|---|---|---|
| Students | `id`, `firstName`, `lastName`, `enrollmentDate`, `courses` (course summaries with `id`, `title`, `credits`; `department` is null) | `firstName`, `lastName`, `enrollmentDate` |
| Instructors | `id`, `firstName`, `lastName`, `hireDate` | `firstName`, `lastName`, `hireDate` |
| Courses | `id`, `title`, `credits`, `department` (department summary with `id`, `name`, `budget`, `startDate`; `instructor` is null) | `title`, `credits`, `department: {id}` identifying an existing department |
| Departments | `id`, `name`, `budget`, `startDate`, `instructor` (instructor DTO) | `name`, `budget`, `startDate`, `instructor: {id}` identifying an existing instructor |

Use `Content-Type: application/json` for writes. Omit `id` on create to use
the SQL-generated ID. On update include the same `id` in the path and body.
Create and delete responses serialize entities, so some navigation fields may
be absent or null; use detail `GET` for the projected read DTO.

## Health

| Method and path | Status and `text/plain` body | Meaning |
|---|---|---|
| `GET /health/live` | `200 Healthy` | The HTTP process can respond; no SQL access. |
| `GET /health/ready` | `200 Healthy`; `503 Unhealthy` | The SQL connection and five application tables answered reads; failures disclose no SQL or exception details. |

The listener only starts after the isolated database bootstrap succeeds.
