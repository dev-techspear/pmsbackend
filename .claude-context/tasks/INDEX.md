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
| BD009 | NVIDIA client behind ILlmClient | pmsbackend | SC002 | P2 | PASS |
| BD010 | Assistant history service and session endpoints | pmsbackend | DB001, BD008 | P2 | PASS |
| BD011 | Assistant read tools | pmsbackend | SC002 | P2 | PASS |
| BD012 | Agent loop and POST /assistant/chat | pmsbackend | BD008, BD009, BD010, BD011 | P2 | PASS |
| BD017 | Pending-operation engine, task and task-list creation | pmsbackend | BD012, DB001 | P2 | PASS |
| BD018 | Project, issue and milestone creation flows | pmsbackend | BD017 | P2 | PASS |
| BD019 | Assistant hardening: injection, redaction and abuse tests | pmsbackend | BD018 | P2 | PASS |
| FD003 | Assistant panel shell (launcher, window, input) on mock data | pmsfrontend | none | P2 | PASS |
| FD004 | Message renderer, data cards and inline confirmation | pmsfrontend | FD003 | P2 | PASS |
| FD005 | Chat create forms: task and task list | pmsfrontend | FD004 | P2 | Pending |
| FD006 | Chat create forms: project, issue and milestone | pmsfrontend | FD005 | P2 | Pending |
| FI003 | Assistant API client and useAssistant hook | pmsfrontend | BD010, BD012, FD003 | P2 | Pending |
| FI005 | Wire the panel and forms to the API (form, confirm, refresh) | pmsfrontend | FI003, FD006, BD018 | P2 | Pending |
| FI006 | assistant-use in the roles page and launcher gating | pmsfrontend | BD008, FD003 | P2 | Pending |
| FI007 | Test runner and required-field tests for the assistant | pmsfrontend | FD006 | P3 | Pending |

Critical path: SC002, BD009 and BD011 and BD008, BD010 (also needs DB001), BD012, BD017, BD018, BD019. UI critical path: FD003, FD004, FD005, FD006, then FI003, FI005 once the API tasks are PASS. There are no backwards dependencies.

## PMS MCP server, P1, added 6 Dec 2026

Spec: `02_Projects/PMS_MCP_PLAN.md`. An MCP endpoint in the PMS API with personal-access-token sign-in, read and write tools, and no delete anywhere. P2, P3 and the Autonomix tasks are in their own files and are not listed here yet.

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| SC003 | Decide the MCP hosting and shape | pmsbackend | none | P1 | Pending |
| BD037 | mcp-use permission and token-management gate | pmsbackend | SC003 | P1 | Pending |
| DB002 | Tables for access tokens, MCP audit and usage | pmsbackend | SC003 | P1 | Pending |
| BD020 | Issue, list and revoke personal access tokens | pmsbackend | DB002, BD037 | P1 | Pending |
| BD021 | Token authentication handler | pmsbackend | BD020 | P1 | Pending |
| SC004 | MCP server project and host wiring | pmsbackend | SC003 | P1 | Pending |
| BD022 | Read tools | pmsbackend | SC004, BD021 | P1 | Pending |
| SC006 | Write safety (cap, dry_run, idempotency, annotations) | pmsbackend | SC004 | P1 | Pending |
| BD023 | Task write tools | pmsbackend | BD022, SC006 | P1 | Pending |
| BD024 | Milestone and task list tools | pmsbackend | BD023 | P1 | Pending |
| SC005 | The no-delete guard | pmsbackend | SC004 | P1 | Pending |
| BD027 | Audit and usage log | pmsbackend | DB002, SC004 | P1 | Pending |
| SC007 | Data safety and prompt-injection tests | pmsbackend | SC004 | P1 | Pending |
| SC008 | MCP test suite | pmsbackend | BD023 | P1 | Pending |
| FD011 | mcp-use row in the roles permission matrix | pmsfrontend | BD037 | P1 | Pending |

Critical path: SC003, DB002 (with BD037), BD020, BD021, SC004, BD022, SC006, BD023, then BD024, SC005, BD027, SC007, SC008. FD011 and FD007 (tokens page, P2) wait for BD037 and BD020. There are no backwards dependencies.

## PMS MCP for every user, by role, added 7 Dec 2026

Spec and handover: `02_Projects/PMS_MCP_Role_Access_HANDOVER.md`. Every user can use the MCP, and each tool works only when the person's own role allows the same action on the screens. Internal roles first; Freelancers only after the parity guard passes.

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| BD039 | MCP tool permission table and enforcement | pmsbackend | BD022, BD023, BD024 | P1 | Pending |
| BD025 | Project and issue tools (create needs proj-create, issue-create) | pmsbackend | BD023, BD039 | P1 | Pending |
| BD029 | Rate limits per token | pmsbackend | SC004 | P1 | Pending |
| SC009 | MCP permission parity guard | pmsbackend | BD039 | P1 | Pending |
| BD042 | Token defaults for non-admin users | pmsbackend | BD020, BD039 | P1 | Pending |
| BD040 | mcp-use on by default for all internal roles | pmsbackend | BD037, BD039, BD029 | P1 | Pending |
| BD041 | Enable the MCP for Freelancers and other external roles | pmsbackend | SC009, BD040, BD029, BD042 | P1 | Pending |
| FD014 | Tokens page shows what my token can do | pmsfrontend | BD042, FD007 | P2 | Pending |

Critical path: BD039, then BD025 and SC009 and BD042 in parallel, BD029 in parallel from the start, then BD040, then BD041 (needs SC009 PASS), then FD014. Backwards dependency: BD025 (numbered earlier) now waits for BD039. Reconcile the stale statuses of BD020 to BD022, BD037, SC008, FD007 and FD008 first (see the status-from-code prompt in `02_Projects/PMS_Sync/prompts`).

## Spear AI Hub feed, added 7 Dec 2026

| ID | Title | Dependencies | Notes |
|---|---|---|---|
| BD043 | portfolio_summary read tool for the Spear AI Hub | BD022, BD039 | Overdue projects, due or slipped milestones, open critical and high issues; no money, rates, emails or names; needs a BD039 permission-table entry; blocks the Hub's PMS connector (techspear-ai-api BD014) |

## MCP billing and hours fix, added 7 Dec 2026

| ID | Title | Dependencies | Notes |
|---|---|---|---|
| BD044 | MCP task tools save estimated hours and billing type | BD023 | Fields are accepted but dropped today; also fills `assignees` |
| SC010 | Guard: every accepted MCP task field is saved | BD044 | Enumerates `McpTaskMutableFields`, shown failing first |
| IF005 | Correct billing and hours on tasks loaded through the MCP | BD044 | One-time data fix for the 102 Spear AI tasks and others |

## PMS lists: filters, sorting, pagination (plan 7 Dec 2026, `02_Projects/PMS_Lists_Filter_Sort_Paging_PLAN.md`)

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| BD049 | Dashboard summary endpoint counted in the database | pmsbackend | none | P1 | Review |
| FD015 | Dashboard uses the summary endpoint | pmsfrontend | BD049 | P1 | Review |
| BD045 | List contract: page, page_size, sort, totals for Projects, Tasks, Issues | pmsbackend | none | P1 | Implemented (on dev and main) |
| FD016 | Shared table: API header sorting, server paging, records per page | pmsfrontend | none | P1 | Implemented (on dev and main) |
| BD050 | Task-list page API; require a real project; refuse deleting a list with tasks | pmsbackend | BD045 | P1 | Implemented (on dev and main) |
| FD018 | Task Lists page | pmsfrontend | FD016, BD050 | P1 | Implemented (on dev and main) |
| BD046 | List contract for every other list endpoint | pmsbackend | BD045 | P1 | Pending |
| BD047 | Server-side filters for every list | pmsbackend | BD045 | P2 | Pending |
| BD048 | Project report endpoint | pmsbackend | BD049 | P2 | Pending |
| FD017 | Left filter column on every list | pmsfrontend | none | P2 | Pending |
| FI011 | Projects and Tasks lists wired | pmsfrontend | BD045, BD047, FD016, FD017 | P1 | Pending |
| FI012 | Issues and Milestones lists wired | pmsfrontend | BD045, BD046, BD047, FD016, FD017 | P1 | Pending |
| FI013 | Every remaining list wired | pmsfrontend | BD046, BD047, FD016, FD017 | P2 | Pending |
| FI014 | Exports and Reports page fetch the full filtered set | pmsfrontend | BD045, BD046, BD048 | P2 | Pending |
| FI015 | Lists inside project detail tabs | pmsfrontend | BD045, BD046, BD047, FD016, FD017 | P1 | Pending |

Critical path: BD045, then BD047 and FD016/FD017 in parallel, then FI011. FD018 needs BD050 deployed first.

## PMS Calendar: personal calendar, tasks and reminders (plan 8 Dec 2026, `02_Projects/PMS_Calendar_PLAN.md`)

**ON HOLD (10 Dec 2026): calendar and meetings, all 21 tasks Deferred; PMS #735-#750 and #755-#759 set to On Hold. Do not start.**

Phase 1: calendar and reminders

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| DB004 | Calendar tables; IsPersonal on Task | pmsbackend | none | P2 | Deferred |
| SC011 | Calendar constants, calendar-use for every role, timezone helper, Ical.Net | pmsbackend | DB004 | P2 | Deferred |
| BD052 | Events API with RRULE expansion and occurrence exceptions | pmsbackend | SC011 | P2 | Deferred |
| BD053 | Personal tasks, private from everyone including Admins | pmsbackend | SC011 | P2 | Deferred |
| BD054 | Reminders API and ReminderDispatcher | pmsbackend | BD052 | P2 | Deferred |
| BD055 | Real notifications: inbox, SignalR, preferences | pmsbackend | BD054 | P2 | Deferred |
| IF006 | Always On; Mail grant pms -> notify; DevLogOnly off in production | pmsbackend | none | P2 | Deferred |
| FD019 | Calendar page (FullCalendar), layers, quick add | pmsfrontend | none | P2 | Deferred |
| FD020 | Notification bell and inbox, Today panel, Calendar settings | pmsfrontend | none | P2 | Deferred |
| FI016 | Wire calendar, quick add, drag-reschedule, reminders | pmsfrontend | BD052, BD053, BD054, FD019 | P2 | Deferred |
| FI017 | Wire notifications and Today panel (SignalR) | pmsfrontend | BD055, FD020 | P2 | Deferred |

Phase 2: meetings and feed (BD056 invite email and BD057 feed can be dropped at phase-2 sign-off)

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| BD056 | Meeting attendees, RSVP, .ics invite email | pmsbackend | BD052, BD054, IF006 | P2 | Deferred |
| BD057 | Personal .ics subscribe feed, hashed revocable token | pmsbackend | BD052, BD053 | P2 | Deferred |
| BD058 | Calendar MCP and Assistant tools | pmsbackend | BD052, BD053, BD054 | P2 | Deferred |
| FD021 | Attendee picker, RSVP buttons, feed link in settings | pmsfrontend | FD019, FD020 | P2 | Deferred |
| FI018 | Wire attendees, RSVP and the feed link | pmsfrontend | BD056, BD057, FD021, FI016 | P2 | Deferred |

Phase 3: phone push (added 9 Dec 2026)

| ID | Task | Repo | Dependencies | Priority | Status |
|---|---|---|---|---|---|
| DB005 | PushSubscriptions table | pmsbackend | DB004 | P2 | Deferred |
| IF007 | VAPID keys in Key Vault; serve sw.js and manifest from Static Web Apps | pmsbackend | none | P2 | Deferred |
| BD059 | Web Push: subscribe API and push channel | pmsbackend | DB005, IF007, BD054, BD055 | P2 | Deferred |
| FD022 | PWA manifest, service worker, phone notification settings, iPhone install guide | pmsfrontend | FD020 | P2 | Deferred |
| FI019 | Wire phone push: subscribe, devices, test notification | pmsfrontend | BD059, FD022 | P2 | Deferred |

Critical path: DB004 -> SC011 -> BD052 -> BD054 -> BD055 -> FI017. FD019, FD020, IF006 and IF007 can start at once. Phase 4 (two-way Microsoft 365) is not scheduled and has no tasks. Schedule slot open (founder decision 6).
