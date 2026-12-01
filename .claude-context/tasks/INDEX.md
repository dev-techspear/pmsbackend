# techspear-pms tasks

Frontend tasks are in this list with `Repo: pmsfrontend`. Storage Hub consumer tasks for PMS (BD014 to BD016, FI004) live in the Storage list.
The `Dependencies` column is the real order. A task is ready when everything it depends on is PASS.
Written 26 Nov 2026 from the plans named in each task's `Spec`. Nothing here has been implemented or reviewed unless its status says so.

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| IF001 | Commit and push the security workflow and Dependabot files | pmsbackend | none | P1 | Pending |
| IF002 | Enable Dependabot alerts and security updates for both PMS repos | pmsbackend | IF001 | P2 | Pending |
| IF003 | Close the post-production testing findings | pmsbackend | none | P1 | Pending |
| SC001 | Refresh API_ENDPOINTS.md | pmsbackend | none | P3 | Pending |
| BD001 | Fix the 3 High vulnerable NuGet packages | pmsbackend | none | P1 | Pending |
| BD002 | Implement the missing /tasks/bulk and /issues/bulk endpoints | pmsbackend | none | P2 | Pending |
| BD003 | Bulk update by external key (upsert) with an ExternalKey column | pmsbackend | BD002 | P2 | Pending |
| BD004 | /health, /ready and /version contract with a guard test | pmsbackend | none | P1 | Pending |
| BD005 | Publish catalog and roles to Spear ID | pmsbackend | none | P3 | Pending |
| BD006 | Telemetry: OpenTelemetry to Application Insights with redaction | pmsbackend | BD004 | P3 | Pending |
| FI001 | Fix the 9 High and 1 Moderate npm vulnerabilities in the frontend | pmsfrontend | none | P1 | Pending |
| FI002 | Task import accepts Excel (.xlsx) and resolves names to ids | pmsfrontend | BD003 | P3 | Pending |

## Assistant (AI chatbot), added 2 Dec 2026

Spec: `02_Projects/PMS_Assistant_PLAN.md`. Native .NET, NVIDIA model, history in SQL. IDs BD014 to BD016 and FI004 are reserved for Storage Hub, so the Assistant skips them. API tasks first; UI tasks FD003 to FD006 build on mock data in parallel.

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| DB001 | Assistant session, message and pending-operation tables | pmsbackend | none | P2 | Pending |
| SC002 | Assistant constants, options and the LLM client interface | pmsbackend | none | P2 | Pending |
| BD008 | assistant-use permission and API gate | pmsbackend | SC002 | P2 | Pending |
| BD009 | NVIDIA client behind ILlmClient | pmsbackend | SC002 | P2 | Pending |
| BD010 | Assistant history service and session endpoints | pmsbackend | DB001, BD008 | P2 | Pending |
| BD011 | Assistant read tools | pmsbackend | SC002 | P2 | Pending |
| BD012 | Agent loop and POST /assistant/chat | pmsbackend | BD008, BD009, BD010, BD011 | P2 | Pending |
| BD017 | Pending-operation engine, task and task-list creation | pmsbackend | BD012, DB001 | P2 | Pending |
| BD018 | Project, issue and milestone creation flows | pmsbackend | BD017 | P2 | Pending |
| BD019 | Assistant hardening: injection, redaction and abuse tests | pmsbackend | BD018 | P2 | Pending |
| FD003 | Assistant panel shell (launcher, window, input) on mock data | pmsfrontend | none | P2 | Pending |
| FD004 | Message renderer, data cards and inline confirmation | pmsfrontend | FD003 | P2 | Pending |
| FD005 | Chat create forms: task and task list | pmsfrontend | FD004 | P2 | Pending |
| FD006 | Chat create forms: project, issue and milestone | pmsfrontend | FD005 | P2 | Pending |
| FI003 | Assistant API client and useAssistant hook | pmsfrontend | BD010, BD012, FD003 | P2 | Pending |
| FI005 | Wire the panel and forms to the API (form, confirm, refresh) | pmsfrontend | FI003, FD006, BD018 | P2 | Pending |
| FI006 | assistant-use in the roles page and launcher gating | pmsfrontend | BD008, FD003 | P2 | Pending |
| FI007 | Test runner and required-field tests for the assistant | pmsfrontend | FD006 | P3 | Pending |

Critical path: SC002, BD009 and BD011 and BD008, BD010 (also needs DB001), BD012, BD017, BD018, BD019. UI critical path: FD003, FD004, FD005, FD006, then FI003, FI005 once the API tasks are PASS. There are no backwards dependencies.
