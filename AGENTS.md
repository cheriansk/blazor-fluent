# AGENTS.md — Universal AI Agent Single Source of Truth

> **CRITICAL RULE FOR ALL AI ASSISTANTS (Gemini, Claude, Cursor, GitHub Copilot)**:
> This document (`AGENTS.md`) is the **authoritative Single Source of Truth** for the entire solution.
> If the user asks to add, update, refine, or remove coding rules, operational constraints, or architectural conventions, **YOU MUST APPLY THE CHANGES DIRECTLY TO THIS FILE (`AGENTS.md`)**.
> Never duplicate or fork rules into assistant-specific config files (`GEMINI.md`, `.cursorrules`, `.github/copilot-instructions.md`). Those files are lightweight pointers to this document.
> For exhaustive deep-dive specifications and code skeletons, consult [`PROJECT_RULES.md`](PROJECT_RULES.md) and [`docs/07-How-To-Extend-and-Developer-Recipes.md`](docs/07-How-To-Extend-and-Developer-Recipes.md).

---

## 🛡️ 1. Operational Guardrails & Command Execution (Cardinal Rules)
- **Direct Implementation on Spec Requests**: Whenever the user requests "Implement `<spec-file>`" (e.g., `Implement @[docs/specs/...requirements.md]`), proceed IMMEDIATELY to applying the code changes directly. Do NOT pause to generate a multi-step execution plan or ask for confirmation, regardless of file count or complexity, unless the user explicitly requested `/plan`. The spec itself is the approved plan.
- **Dotnet Build & Test Restriction**: NEVER run `dotnet build`, `dotnet test`, `dotnet run`, `dotnet ef`, or `msbuild` without explicit confirmation or direct request from the user. When code verification is ready, present the changes and ask the user for permission before running any build or test command.
- **Git Restrictions**: NEVER execute any git commands (`git status`, `git add`, `git commit`, `git checkout`, `git reset`, `git restore`, `git push`, etc.). Leave all changes unstaged in the working tree for the developer.
- **Documentation & Comment Integrity**: Preserve all existing comments, XML docstrings, and architectural notes unrelated to your immediate edit.
- **AI Pending-Review Tagging**: Whenever an AI agent creates or modifies a file (`.cs`, `.razor`, `.css`, `.js`, `.md`, `.json`, `.ps1`), it MUST add a pending-review marker at the top of the file so developers can track unreviewed AI changes (run `pwsh scripts/Find-PendingAiReviews.ps1` to list them; human reviewers remove the marker once reviewed). Generated `.html` files in `datadictionary` are excluded:
  - `.cs`, `.js`, `.ts`: `// [NEED-HUMAN-REVIEW]`
  - `.css`: `/* [NEED-HUMAN-REVIEW] */`
  - `.razor`: `@* [NEED-HUMAN-REVIEW] *@`
  - `.md`: `<!-- [NEED-HUMAN-REVIEW] -->`
  - `.ps1`, `.py`, `.yml`: `# [NEED-HUMAN-REVIEW]`
  - `.json`: `"_needHumanReview": true` (when schema permits)

---

## 📝 2. Mandatory Observability: Correlation IDs, Structured Logging & Zero Error Leakage

### A. Unified Correlation ID as the Single Incident Reference
- **Single Source of Truth for Tracing**: The active `ICorrelationContext.CorrelationId` is the universal trace identifier across the entire solution (Web, API, Jobs, Database Audit).
- **On-Screen Reference ID**: Whenever a user action fails (saving, retrieving, submitting, or navigating), the UI MUST display only safe, high-level guidance paired with the active **Correlation ID as the Reference ID**:
  > *"Unable to save changes. Please try again or share Reference ID: `{CorrelationId}` with your administrator."*
- **Local Dev & Production Traceability**: Because the on-screen reference ID matches the ambient `CorrelationId`, developers and support can immediately grep local console logs, Serilog files, or Seq/Application Insights for that exact token to see the full causal chain and callstack.
- **Outbound HTTP Calls**: Always attach `X-Correlation-Id` using `CorrelationIdDelegatingHandler` on all typed HTTP clients.

### B. Strict Zero Sensitive Error Leakage Law
- **Zero Raw Exceptions on Screen**: NEVER display raw exception messages (`ex.Message`), stack traces, SQL syntax/foreign key constraints, or internal entity schemas to the user in HTML, toasts, or error cards.
- **Error Boundaries & Feedback**: All error boundary cards (`AppErrorBoundaryComp`), dialogs, and validation bars must render user-friendly text + the active `CorrelationId`.
- **Server-Side Full Fidelity**: The complete exception object (`ex`), callstack, tenant ID, and user ID must be recorded on the server via `Logger.LogError(ex, "Failed to {Operation}. CorrelationId: {CorrelationId}", operation, correlationId)`.
- **REST API Responses**: API error payloads must return standardized RFC 7807 `ProblemDetails` or `Result.Failure(errorMessage)` with sanitized messages and the `TraceId` / `CorrelationId`, never unhandled exception stack traces.

### C. Zero Swallowed Exceptions Law
- **Zero Swallowed Exceptions**: Never write empty `catch { }` or `catch (Exception) { }` blocks. Every catch block MUST either:
  1. Log the exception with appropriate severity via `ILogger<T>` (`Logger.LogError(ex, "...")` or `Logger.LogWarning(ex, "...")`).
  2. Handle intentional cancellation (`catch (OperationCanceledException)`) when unmounting or cancelling async operations.
  3. Re-throw if the operation cannot recover (`throw;`).
- **Structured Error Logging**: Always pass the `Exception` object as the first parameter to logger methods (`Logger.LogError(ex, "Context message with {TemplateProperty}", value)`), preserving the callstack. Never format message strings using string interpolation (`$""`) in logger calls.
- **Mandatory Logger Injection**: Every Blazor code-behind (`.razor.cs`), Razor component (`.razor`), and backend service handling async operations, event subscriptions, or lifecycle tasks MUST inject `ILogger<TComponent>` or `[Inject] private ILogger<TComponent> Logger { get; set; } = default!;`.

---

## 🏛️ 3. Base Template Preservation & Downstream Extension Law
- **Protected Base Files**: Core entity base classes (`BaseEntity`, `AuditableEntity`, `TenantAuditableEntity`), security pipelines, global interceptors, and core UI wrappers (`Csk*`) represent the architectural foundation.
- **No Direct Modification of Base Files**: NEVER delete, rename, or strip architectural invariants from these protected starter files.
- **The `.Custom.cs` Extension Pattern**: Keep base files clean for upstream template syncs by extending them in separate files:
  - **`.cs` (Entities, Services, Validators)**: Author a separate `*.Custom.cs` partial class (e.g., `TaskEntity.Custom.cs`) or inherit base types.
  - **`.razor.cs` (Code-Behind)**: Author a separate `*.razor.Custom.cs` partial class in the exact same namespace for downstream `[Inject]` properties, fields, and methods.
  - **`.razor` (Markup)**: Markup cannot be partial-split; wrap or compose base components inside new `*Comp.razor` / `*Page.razor` / `*Modal.razor` files in `BlazorEnterprise.Web`.
  - **Enums (`DataListTypes`)**:
    - *Adding a new enum*: Place it in a separate `*CustomTypes.cs` file.
    - *Adding a member to an existing base `enum`*: C# `enum`s cannot be `partial` — add it minimally to the base `enum` file and tag with `[NEED-HUMAN-REVIEW]`.
    - *Disabling an existing base `enum` value*: Never delete or renumber existing values if DB rows reference them; mark `[Browsable(false)]` / `[Obsolete]` or filter in `<DataListSelect>`.
  - **Worst-Case Scenarios Requiring Base-File Edits**: Only edit a base file directly when (1) changing an existing non-`virtual` method's internal logic/signature, (2) modifying existing `.razor` markup that cannot be wrapped, or (3) adding/disabling a member on an existing base `enum`. Keep such edits minimal and tagged with `[NEED-HUMAN-REVIEW]`.
- **Strict `TG*` Roslyn Analyzer Compliance (`TG001`–`TG027`)**: Never suppress (`#pragma warning disable`), bypass, or work around `TG*` analyzer errors. Always follow the `ALLOWED APPROACH` up front while coding:
  - `TG001` / `TG002` (Base `.cs` files): Never edit protected base files or signatures; extend via `*.Custom.cs` partial classes or inherit base types.
  - `TG004` / `TG021` (Base `.razor` / `Csk*` UI): Never edit protected `Csk*` or base `.razor` files; wrap or compose them in `BlazorEnterprise.Web` components.
  - **Sync New `TG*` Rules**: Whenever a new `TG*` rule is added to `TemplateGuard.Analyzers`, its rule ID and `ALLOWED APPROACH` MUST also be added to `AGENTS.md` so agents follow the standard up front while coding rather than discovering it during compilation.

---

## 🏛️ 4. Clean Architecture & Solution Topology (.NET 10, C# 13)
- **Strict Inward Dependency Flow**:
  - `BlazorEnterprise.Shared`: Shared DTOs, contracts, attributes, and `DataListTypes` enums. Zero internal dependencies.
  - `BlazorEnterprise.Core`: Pure domain entities, value objects, FluentValidation validators, and service contracts (`I*Service` in `Core/Contracts/`). Zero persistence or UI dependencies.
  - `BlazorEnterprise.Persistence`: 100% of EF Core `AppDbContext`, `IEntityTypeConfiguration<T>`, interceptors, migrations, and data service implementations. Never reference `Infrastructure` or UI projects.
  - `BlazorEnterprise.Infrastructure`: External integrations (SMTP, Teams, S2S tokens, HTTP Engine client, CSP/security middleware, observability). Never reference `Persistence`.
  - `BlazorEnterprise.RulesEngine`: Pure calculation and business rules engine.
  - `BlazorEnterprise.Jobs`: All background queue listeners, periodic schedulers, batch job handlers, and file import pipelines.
  - `BlazorEnterprise.Worker`: Thin headless console host shell (~60 lines). **Zero batch job implementations belong in `Worker`**; all jobs reside in `BlazorEnterprise.Jobs`.
  - `BlazorEnterprise.Shared.UI`: Reusable Native Material Design 3 (`Csk*`) UI components, SVG icons (`CskIcons`), theme tokens, and `<CskWizardModal>` framework RCL.
  - `BlazorEnterprise.Web` & `BlazorEnterprise.Api`: Interactive Blazor Server UI composition root and REST/Minimal API processing engine.
  - `BlazorEnterprise.AppHost`: .NET Aspire local startup orchestration only. Do not refactor `AppHost` unless explicitly asked.

---

## ⚖️ 5. Domain Entities, Enums, DTOs & Roslyn Analyzer Laws (`TG006` – `TG027`)
All code is governed at compile time by `TemplateGuard.Analyzers`:
- **`TG006` (`*Enum` Suffix Law)**: Every enum in `BlazorEnterprise.Shared.DataListTypes` MUST end with `Enum` (e.g., `TaskLevelEnum`, `ActivityTaskStatusEnum`). Suffixes `Lst`/`List` and `Dtl`/`Detail` are strictly forbidden.
- **`TG007` (`*Entity` Suffix Law)**: Every domain entity and abstract entity base class in `BlazorEnterprise.Core` MUST end with `Entity` (e.g., `TaskEntity`, `ActionItemEntity`).
- **`TG008` (Inheritance & Lifecycle Markers)**:
  1. Inherit `TenantAuditableEntity` (tenant-scoped), `AuditableEntity` (host-wide), or `BaseEntity`.
  2. Implement tenancy boundary: `ITenantEntity` or `IGlobalEntity`.
  3. Implement **exactly one** deletion lifecycle marker: `ISoftDeletableEntity`, `IHardDeletableEntity`, or `IImmutableEntity`.
  4. Implement **exactly one** versioning marker: `IUnversionedEntity` (empty — non-versioned domain entities), `IVersionedEntity` (empty — domain entities enrolled in the Draft-Area Versioning Framework, always **1 live row per record** with zero version columns), or `IVersionableEntity` (`VersionedRowEntity` carrying `RelId`, `VerNum`, `ParentRowId`, `SetVersionNumber`). Drafts are grouped by `VersionedHeaderEntity` (at most 1 `Open` draft per scope, self-service approval, 4-year retention), diffed/merged via `IEntityMatcher<T>` / `IEntityCopier<T>` driven by allowlist JSON profiles (`matchKeys`, `compareAndOverwrite`), and absent import rows are marked `Missing` (never auto-deleted). See **Section 10** for the full architecture and enrollment checklist.
  5. **Same-Marker Child Inheritance**: If a child entity extends a parent entity, it MUST keep the same versioning marker as its parent (no mixing).
  6. **No Cross-Boundary FKs / Collections**: An `IUnversionedEntity` cannot reference `IVersionedEntity` / `IVersionableEntity` via foreign key or navigation collection, and vice versa.
  7. If implementing `IProjectScopedEntity`, MUST also implement `ITenantEntity`.
- **`TG009` (Companion Validator Law)**: Every concrete entity must have a companion `AbstractValidator<TEntity>` in `BlazorEnterprise.Core` enforcing single-entity invariants (never inject `DbContext` into validators).
- **`TG010` (Companion EF Configuration Law)**: Every mapped concrete entity must have a companion `IEntityTypeConfiguration<TEntity>` in `BlazorEnterprise.Persistence/Configurations/` using EF Core Fluent API only (no EF mapping attributes on entities).
- **`TG011` (`DateOnly` Strictly Prohibited)**: Never use `DateOnly` or `DateOnly?` in entities, DTOs, services, or UI. Always use UTC `DateTime` (`timestamptz`). Compare business dates using `.Date` or half-open intervals (`< nextDay && >= targetDate`).
- **`TG012` (3NF Normalization & `[NotMapped]` Law)**: Persist only foreign key `Guid` properties (`UserEntityId`, `ProjectId`). Never persist duplicate mutable strings (`UserName`, `UserEmail`, `AuthorName`). Expose convenience forwarders with `[NotMapped]` and `.Include(...)` the navigation property in queries.
- **`TG013` – `TG015` (DataList Enum Taxonomy & Extensions)**:
  - Decorate every enum in `DataListTypes` with `[LifecycleEnum]` (requiring `AllowedTransitions` in a companion `*Definitions` class) or `[ClassificationEnum]`, and decorate every member with `[Display(Name = "...")]`.
  - Direct calls to `Enum.Parse`, `Enum.TryParse`, `Enum.GetValues`, or `Enum.GetNames` are **forbidden (`TG013`)**. Always use `DataListExtensions` (`.ToEnum<T>()`, `.TryToEnum<T>()`, `.GetDisplayName()`, `.GetCode()`, `DataListExtensions.GetDataListItems<TEnum>()`).
- **`TG027` (Zero Hardcoding & Zero Defaulting Law Across Entities, DTOs, Models, Configs & Migrations)**:
  - Governs all classes inheriting `BaseEntity`, all types ending in `Dto`, `Request`, `Response`, `Model`, `ViewModel`, `Record`, all C# `record` types, all `IEntityTypeConfiguration<T>` classes, and all EF Core `Migration` files.
  - **Permitted Initializers (Structural & Null-Safety only)**:
    - Empty strings: `""` or `string.Empty`
    - Empty collections: `[]`, `new()`, `new List<...>()`, `new HashSet<...>()`, `new Dictionary<...>()`
    - Sequential UUIDv7 keys: `Guid.CreateVersion7()`
    - Null suppression: `null!`
  - **Strictly Prohibited Initializers (Compile Error)**:
    - Enum defaults (e.g., `= TaskStatusEnum.Open`, `= TaskPriorityEnum.Medium`)
    - Magic numbers (e.g., `= 0`, `= 42`, `= 100`)
    - Magic strings (e.g., `= "USD"`, `= "Active"`, `= "Default"`)
    - Booleans (e.g., `= true`, `= false`)
    - Dates (e.g., `= DateTime.UtcNow`)
  - **UI Form Defaulting**: Default values belong in component lifecycle initialization (e.g., `OnInitialized()`), never baked into contracts or entity definitions.
  - **Zero Database / EF Core / Migration Defaulting (Fail-Closed)**: Never configure `.HasDefaultValue(...)`, `.HasDefaultValueSql(...)`, or `defaultValue:` / `defaultValueSql:` in `IEntityTypeConfiguration<T>` or EF Core migrations for domain/business properties (enums, status, level, flags, amounts). All required values must be explicitly supplied by the application/validators so missing values fail closed rather than silently defaulting.

---

## ⚡ 6. Blazor Server, EF Core & Concurrency Rules
- **Zero Direct `AppDbContext` Injection**: NEVER inject `AppDbContext` directly into Blazor components, pages, or domain services. Always inject `IDbContextFactory<AppDbContext>` and create a per-operation context: `await using var db = await _dbFactory.CreateDbContextAsync(ct);`.
- **No `Task.WhenAll` or `Parallel.*` (`TG026`)**: Always `await` async database/service calls sequentially in Blazor lifecycle methods (`OnInitializedAsync`, `OnParametersSetAsync`) and persistence services.
- **Circuit Boundary Protection**: All async event handlers (such as `HandleProjectChanged` or event subscriptions) MUST wrap operations in a structured `try / catch` block with `Logger.LogError(ex, ...)`. Fire-and-forget `_ = InvokeAsync(...)` without error handling is strictly forbidden.
- **Timer Lifecycle**: Periodic timers (`PeriodicTimer`) must pass a `CancellationToken` linked to component disposal so disconnected circuits terminate background polling cleanly.
- **Constant-Time $O(1)$ Batch Querying**: Never execute database queries inside iterative loops (`foreach`). Pre-aggregate child records using batch `GroupBy` projections.
- **Split Queries on Sibling Collections**: Append `.AsSplitQuery()` when eagerly loading multiple 1:N collections to eliminate SQL Cartesian cross-join multiplication.
- **Global `NoTracking` Default**: `AppDbContext` defaults to `QueryTrackingBehavior.NoTracking`. Chain `.AsTracking()` explicitly whenever loading an entity to mutate and call `SaveChangesAsync()`.
- **Captive Dependency Prevention**: Never inject `Scoped` services into `Singleton` services; use `IServiceScopeFactory` inside background workers/singletons.
- **Multi-Tenancy & Dual-Gate AuthZ**: Never default or assume `TenantId` (resolve via `ITenantContext`). Enforce authorization at both the page level (`AuthorizedPageComponentBase`) and service layer (`IProjectAuthorizationService.EnsureCanVisitAsync` / `EnsureCanEditAsync`). Sanitize user HTML/text via `IInputSanitizer.SanitizeHtml()`.

---

## 🎨 7. UI, Native Material Design 3 (`Csk*`) & Strict CSP Rules
- **RCL Component Boundary**: Reusable domain-agnostic UI controls (`Csk*`), inputs, editors, and theme tokens live strictly in `BlazorEnterprise.Shared.UI` with collocated static assets (`_content/BlazorEnterprise.Shared.UI/...`).
- **Domain UI Locality**: Business-specific pages, workflows, and modals bound to application services reside in `BlazorEnterprise.Web`.
- **Razor File Naming Taxonomy**: Every `.razor` file (except framework roots) must end with `*Page.razor` (routable `@page`), `*Comp.razor` (embedded component), `*Modal.razor` (dialog), `*Popup.razor` (flyout), or `*Layout.razor`.
- **Csk* Stateless Primitives & Error Surfacing Law**:
  - Stateless native UI primitives (`Csk*`) in `BlazorEnterprise.Shared.UI` without async work, service injection, or error handling are exempt from the mandatory logger injection and `*Comp` suffix rules.
  - **Zero Swallowed Errors in Primitives**: Primitives must NEVER swallow, hide, or convert exceptions into text. A `catch` is permitted only for intentional cancellation (`OperationCanceledException`), `JSDisconnectedException` during circuit unmount, or cleanup that rethrows (`throw;` or `finally`). Any failure must bubble up to the caller or an `OnError` `EventCallback<Exception>` so consuming pages and `AppErrorBoundaryComp` can log with Correlation ID and display the on-screen Reference ID.
- **Code-Behind Threshold (30 Lines)**: If `@code` exceeds 30 lines or injects services, split it into a companion `.razor.cs` partial class using `[Inject]` properties.
- **Native Material Design 3 (`Csk*`) Exclusivity**:
  - Strictly use the native **`Csk*`** components from `BlazorEnterprise.Shared.UI` (`<CskButton>`, `<CskTextInput>`, `<CskTextArea>`, `<CskSelect TOption="..." TValue="...">`, `<CskOption>`, `<CskDatePicker>`, `<CskCheckbox>`, `<CskSwitch>`, `<CskRadioGroup>`, `<CskDataGrid>`, `<CskDialog>`, `<CskCard>`, `<CskBadge>`, `<CskMessageBar>`, `<CskSpinner>`, `<CskTabs>`, `<CskTooltip>`, `<CskWizardModal TState="...">`, and `<CskIcon Icon="CskIcons.*" />`).
  - Use `<DataListSelect TEnum="..." TValue="..." />` (which wraps `<CskSelect>`) for domain `DataListTypes` enums.
  - Never introduce third-party UI libraries or external CSS frameworks (Fluent UI V5, MudBlazor, Bootstrap, Tailwind).
- **Strict Content Security Policy (CSP) Security Law (`PureStrict`)**:
  - **Zero Inline Scripts or Event Handlers**: Never generate inline `<script>` tags, `javascript:` URIs, inline DOM event attributes (`onclick`, `onload`, `onchange`), `eval()`, `new Function()`, or `unsafe-inline` / `unsafe-eval` CSP directives.
  - **Zero Inline Styles**: Never use inline `style="..."` attributes or `<style>` blocks in `.razor` files; use scoped CSS (`.razor.css`), Material 3 design tokens, or stylesheet classes.
  - **Self-Hosted Assets Only**: Never load external CDN scripts, stylesheets, or fonts; all static assets must be self-hosted under `wwwroot` or `_content/BlazorEnterprise.Shared.UI/...`.
  - **Isolated JS Interop**: All JavaScript interop must live in dedicated `.razor.js` ES modules loaded via `IJSRuntime` (`Import` / `InvokeAsync`), never via raw script injection.

---

## 🧠 8. Modular Skills Library Reference
Always consult the 11 modular engineering skills before designing, writing, or refactoring code:
- Directory locations: `.gemini/skills/`, `.cursor/skills/`, `.claude/skills/`, and `.github/skills/`.
- To sync skills across tools after editing, run: `pwsh scripts/sync-ai-skills.ps1`.
- Available skills:
  1. `aspnet-core`: ASP.NET Core idioms, middleware, dependency injection.
  2. `author-component`: Native Material 3 Razor component authoring conventions.
  3. `blazor`: Blazor Server state management, rendering lifecycle, and event handling.
  4. `collect-user-input`: Native Material 3 form design, data binding, and FluentValidation integration.
  5. `coordinate-components`: EventCallbacks, cascaded parameters, and cross-component messaging.
  6. `entity-framework-core`: Entity configuration, migrations, navigations, and auditable tenancy.
  7. `fetch-and-send-data`: Delegating handlers, `X-Correlation-Id`, HTTP clients.
  8. `optimizing-ef-core-queries`: $O(1)$ batch queries, `.AsSplitQuery()`, projection optimization.
  9. `plan-ui-change`: Native Material 3 layout planning and UX hierarchy.
  10. `support-prerendering`: Circuit restoration and prerender-safe initialization.
  11. `use-js-interop`: CSP-compliant isolated ES modules via `IJSRuntime`.

---

## 📦 9. File Import, Staging & Batch Processing Pipeline (`Upload → Stage 1 → Stage 2a → Stage 2b`)
Every file import batch MUST follow this exact end-to-end design and runtime lifecycle:

1. **Enum & Domain Entity (`Shared`, `Core`, `Persistence`)**:
   - Add the new member to `ImportFileTypeEnum` in `BlazorEnterprise.Shared.DataListTypes` with `[Display(Name = "...")]`.
   - **Domain-Based Enum Naming Only**: `ImportFileTypeEnum` members MUST represent business/domain types only (e.g., `Tasks`, `ProgramCalendar`, `ScanFindings`) — **never** include file-format suffixes (`Excel`, `Word`, `Csv`, `Json`, `Xml`, `Zip`). File-format filtering belongs on the UI file picker (`accept`) and extension detection in `GenericTabularJsonBatchStager`.
   - If the `FileType` targets a new domain table, create `<Name>Entity` (`TG007`, `TG008`, `TG027`), `<Name>EntityValidator` (`TG009`), `<Name>EntityConfiguration` (`TG010`), and add `DbSet<<Name>Entity>` to `AppDbContext`.
2. **Upload Phase (Fast & Decoupled)**:
   - Store the encrypted file as-is in blob storage (`tenants/{tenantId}/projects/{projectId}/imports/{importFileId}{ext}`) and create **1 `ImportFileEntity` row** (`Status = Uploaded`).
   - **Never** extract `.zip` archives or parse file contents during upload.
3. **Stage 1 — Generic Raw Staging (`GenericTabularJsonBatchStager` in `BlazorEnterprise.Jobs`)**:
   - **Never create file-specific stagers.** All formats (`.xlsx`, `.csv`, `.txt`, `.docx`, `.zip`) use `GenericTabularJsonBatchStager`.
   - Keep `staging.StagedFileImports` compact:
     - `.xlsx`: 1 row per Excel sheet.
     - `.txt` / `.csv`: 1 row per file (`{"Lines": [...]}` without delimiter splitting).
     - `.docx`: 1 row per file (`{"Paragraphs": [...], "Tables": [...]}`).
     - `.zip`: Extract in Stage 1 using `ZipExtractionRule` and write 1 `StagedFileImportEntity` row per inner file (`OriginalFileName` = relative path inside the archive).
4. **Stage 2a — AI / Document Parsing (`.docx` / unstructured files only, `BlazorEnterprise.Jobs`)**:
   - `DocumentParsingService` / `DocumentParsingJobHandler` reads raw JSON from `staging.StagedFileImports`, extracts structured fields, and writes `app.DocumentParsingResults` (`Status = PendingReview`).
5. **Pre-API Generic Schema Validation (`StagedSchemaValidator` in `BlazorEnterprise.Shared` → `Jobs`)**:
   - `StagedSchemaValidator` runs in `Jobs` **before** calling the Cloud API (for both non-extracted tabular/delimited files and extracted `.docx` files) to check required sheets/columns, not-null/not-empty values, and basic data types.
   - Failures emit unified `FileValidationError(SheetName, RowIndex, ColumnName, ErrorMessage, AttemptedValue)` and halt before the API call.
6. **Stage 2b — File-Specific Business Validation & Transform (`BlazorEnterprise.RulesEngine` + `BlazorEnterprise.Api`)**:
   - Create `<Name>CloudProcessor : BaseCloudProcessor` in `BlazorEnterprise.RulesEngine/BatchProcessing/Processors/` and register it in `BlazorEnterprise.Api/Program.cs` (`AddSingleton<BaseCloudProcessor, <Name>CloudProcessor>()`).
   - Keep **only** file-specific business validations and proprietary transforms in `BaseCloudProcessor`, returning `ProcessBatchRespDto` with `ProcessedDomainRowDto[]` (or `FileValidationError[]`).
7. **Local Domain Commit (`BlazorEnterprise.Jobs`)**:
   - Create `<Name>BatchDomainCommitter : IBatchDomainCommitter` in `BlazorEnterprise.Jobs/FileImports/Committers/` to persist `ProcessedDomainRowDto[]` (or emit into `IVersioningService.CreateDraftAsync(...)` for `IVersionedEntity` features) and mark `staging.StagedFileImports` rows `IsProcessed = true, Status = "Processed"`.
8. **Import Status UI (`FileImportPage.razor`)**:
   - Imported file names are clickable and open a `<CskDialog>` showing overall file status (`Imported`, `Staged`, `Stage Failed`, `Processed`, `Process Failed`) and per-staged-entry status from `staging.StagedFileImports`.
9. **Fail-Closed DB Persistence & Actionable Validation Tracking**:
   - **Never Hardcode Required DB Fields**: When persisting to PostgreSQL, required fields must never be hardcoded or silently defaulted. If a required field is missing, fail closed, log a structured error with `CorrelationId` for administrators, and require explicit user validation.
   - **Track All Batch & API Validation Errors**: All data validation errors during batch staging (`Jobs`) and Stage 2b (`Api` / `RulesEngine`) must be checked and tracked as unified `FileValidationError` items (`ImportFiles.ValidationErrorsJson` / `DocumentParsingResults`) so the user can review, fix, re-import, and re-run.

---

## 🔄 10. Draft-Area Versioning & Comparison Framework (Authoritative Implementation Guide)
All versioned features (both **File Import** and **On-Screen User Edit** scenarios) MUST use the centralized **Draft-Area Versioning Framework**. Never add version columns (`VerNum`, `RelId`, `ParentRowId`, `RevisionHeaderId`) directly to domain entities.

### A. Three Marker Interfaces (`IMarkerEntity.cs` + `TG008`)
Every concrete entity in `BlazorEnterprise.Core` MUST implement **exactly one** of these three markers:
1. **`IUnversionedEntity`** (empty marker): Standard domain entities that do not participate in versioning (e.g., `TenantEntity`, `ProjectEntity`, `VersionedHeaderEntity`).
2. **`IVersionedEntity`** (empty marker): Domain entities enrolled in the versioning framework (e.g., `CalendarEntity`). They **always store 1 live row per record** with **zero version columns** so all queries, rollups, health calculations, and RLS policies read live data directly.
3. **`IVersionableEntity`** (`RelId`, `VerNum`, `ParentRowId`, `SetVersionNumber(int)`): Implemented **exclusively** by the intermediate draft row table `VersionedRowEntity`.
- **Abstract Base Entities Must Not Declare a Versioning Marker**: Abstract base classes (`BaseCalendarEntity`, `BaseTaskEntity`, `TaskEntity`, `RAIDTaskEntity`) must **not** declare `IUnversionedEntity` or `IVersionedEntity` (`TG008` skips abstract classes). Each **concrete** subclass explicitly declares `IUnversionedEntity` or `IVersionedEntity` so sibling concrete entities can independently opt into versioning.
- **No Cross-Boundary FKs (`TG008`)**: An `IUnversionedEntity` cannot have a navigation/FK to an `IVersionedEntity` or `IVersionableEntity` and vice versa. `VersionedRowEntity` therefore links to `VersionedHeaderEntity` (`VersionedHeaderId`) and live domain rows (`DomainRowId`) via **soft `Guid`s** (no EF navigation properties across boundaries).

### B. Entity, Interface & Class Map
| Layer | Type | Role |
| :--- | :--- | :--- |
| `Shared` | `VersioningTypes.cs` | Enums: `VersionedFeatureTypeEnum`, `VersionedSourceEnum` (`FileImport`, `UserEdit`), `VersionedHeaderStatusEnum` (`Open`, `Finalized`, `Discarded`), `VersionedRowChangeTypeEnum` (`Added`, `Modified`, `Unchanged`, `Missing`), `MergeModeEnum` (`OverwriteAll`, `MergeOneByOne`). |
| `Core` | `VersionedHeaderEntity` (`IUnversionedEntity`) | Lightweight 3NF batch/draft pointer in `app.VersionedHeaders`. Holds `FeatureType`, `ScopeLevel`, `ProgramId?`, `ProjectId?`, `Source`, `SourceImportFileId?`, `SourceStagedImportId?`, optional `Name` (for `UserEdit` only — `FileImport` resolves `OriginalFileName` from `ImportFileEntity`), `OwnerUserId`, monotonic `VerNum`, `Status`, `FinalizedAtUtc?`, `FinalizedBy?`, `RetentionUntilUtc?`. Filtered unique index enforces **at most 1 `Open` draft per scope**. |
| `Core` | `VersionedRowEntity` (`IVersionableEntity`) | Intermediate draft row in `app.VersionedRows`. Holds `VersionedHeaderId` (soft Guid), `EntityType`, `DomainRowId?` (null = new row), `ParentVersionedRowId?` (parent-before-child ordering), `ChangeType`, `PayloadJson` (`jsonb`), `BaseSnapshotJson` (`jsonb`), `FieldDecisionsJson` (`jsonb`), plus `RelId`, `VerNum`, `ParentRowId`. |
| `Core` | `IMergeProfileProvider` | Loads per-entity allowlist rules (`VersioningMergeProfile`: `MatchKeys`, `CompareAndOverwrite`). |
| `Core` | `IEntityMatcher<TDomain>` | Determines whether a draft `PayloadJson` matches an existing live `TDomain` row. |
| `Core` | `IEntityCopier<TDomain>` | Computes `FieldDiffDto` diffs and selectively copies approved fields from `PayloadJson` into `TDomain`. |
| `Core` | `IVersioningService` | Public contract: `GetOpenDraftAsync`, `CreateDraftAsync`, `SaveDraftRowsAsync`, `GetDraftRowDiffsAsync`, `SaveFieldDecisionsAsync`, `FinalizeDraftAsync`, `DiscardDraftAsync`, `GetDraftHistoryAsync`, `CompareVersionsAsync`, `ExportComparisonMarkdownAsync`. |
| `Persistence` | `VersioningMergeProfiles.json` + `JsonMergeProfileProvider` | Per-entity **fail-closed allowlist** JSON config (`matchKeys` + `compareAndOverwrite` only). Any property not listed in `compareAndOverwrite` (e.g., `Comments`, `Description`, audit fields) is **automatically ignored** and never overwritten. |
| `Persistence` | `DefaultJsonEntityMatcher<T>` & `DefaultJsonEntityCopier<T>` | Default JSON-driven matcher and copier registered as open generics in DI; any entity needing custom matching/copying can register a specialized implementation. |
| `Persistence` | `IPersistenceVersionedEntityAdapter` | Plugin interface decoupling `VersioningService` from specific domain tables (`CanHandle`, `EntityTypeName`, `PopulateDraftRowsAsync`, `ComputeDraftDiffsAsync`, `ApplyDraftRowsAsync`). Pilot implementation: `CalendarVersionedEntityAdapter`. |
| `Persistence` | `VersioningService` | Feature-agnostic engine orchestrating all draft lifecycles, single-transaction finalization, version-to-version JSON comparison (`CompareVersionsAsync`), and Markdown report export (`ExportComparisonMarkdownAsync`). |
| `Web` | `VersionedDraftReviewComp.razor` / `.cs` / `.css` | Reusable native `Csk*` component supporting both **Draft & Apply** (Create Draft, Save Draft Edits, field-by-field checkboxes, Overwrite All, Merge 1-by-1, Discard) and **Compare Versions** (Left vs. Right version pickers + read-only diff + Generate Report `.md`). |

### C. Non-Negotiable Behavioral Rules
1. **Single Open Draft**: At most **1 `Open` draft** per `(TenantId, FeatureType, ProgramId, ProjectId)` (enforced in both `VersioningService.CreateDraftAsync` and PostgreSQL filtered unique index `UX_VersionedHeaders_OneOpenDraftPerScope`).
2. **Self-Service Approval**: Whoever imports the file or creates the draft reviews and activates it (`Open → Finalized` or `Discarded`).
3. **Continuous On-Screen Editing (`UserEdit`)**: Creating a `UserEdit` draft snapshots live rows into `VersionedRowEntity`. Users may edit and save (`SaveDraftRowsAsync`) repeatedly without touching live domain rows until they click **Activate**.
4. **Delete Semantics (`Missing`)**: Live domain rows absent from a re-import are classified as `VersionedRowChangeTypeEnum.Missing` — **never auto-deleted** on finalize.
5. **Merge Modes**: On finalize, the user chooses either `MergeModeEnum.OverwriteAll` (copies all `compareAndOverwrite` fields) or `MergeModeEnum.MergeOneByOne` (copies only fields explicitly approved in `FieldDecisionsJson`).
6. **4-Year Retention**: Finalizing sets `RetentionUntilUtc = FinalizedAtUtc.AddYears(4)`.
7. **3NF Pointer Rule**: Never duplicate `ImportFileEntity.OriginalFileName` into `VersionedHeaderEntity.Name` for `FileImport` drafts; pass `name: null` and `sourceImportFileId` so display names resolve from `ImportFileEntity`.

### D. Step-by-Step Checklist to Enroll a New Versioned Feature
1. **Mark the domain entity** with `IVersionedEntity` (replacing `IUnversionedEntity`) — do **not** add any version columns to it.
2. **Add the feature** to `VersionedFeatureTypeEnum` in `BlazorEnterprise.Shared/DataListTypes/VersioningTypes.cs`.
3. **Add its allowlist profile** (`matchKeys` and `compareAndOverwrite`) to `src/BlazorEnterprise.Persistence/Services/Versioning/VersioningMergeProfiles.json`.
4. **Implement `IPersistenceVersionedEntityAdapter`** (e.g., `<Feature>VersionedEntityAdapter`) in `BlazorEnterprise.Persistence/Services/Versioning/` using `IEntityMatcher<TDomain>` and `IEntityCopier<TDomain>`, and register it in `PersistenceExtensions.cs`.
5. **For File Imports**: In `<Feature>BatchDomainCommitter`, call `IVersioningService.CreateDraftAsync(..., VersionedSourceEnum.FileImport, name: null, rows: ..., sourceImportFileId: file.Id)` instead of writing directly to the live domain table.
6. **For UI**: Embed `<VersionedDraftReviewComp FeatureType="..." ScopeLevel="..." ProgramId="..." ProjectId="..." />` on the feature's screen to automatically get Draft Review, On-Screen Draft Editing, Version-to-Version Comparison, and Markdown Report export.
7. **Add Tests**: Add unit tests in `BlazorEnterprise.Persistence.Tests/Versioning/` verifying 1-open-draft enforcement, ignored-field protection, `Missing` detection, `OverwriteAll` vs `MergeOneByOne`, and `CompareVersionsAsync`.
