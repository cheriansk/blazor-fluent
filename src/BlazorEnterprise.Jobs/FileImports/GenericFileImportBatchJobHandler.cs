// [NEED-HUMAN-REVIEW]
using System.Globalization;
using System.Text.Json;
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Domain.Imports;
using BlazorEnterprise.Core.Domain.Tasks;
using BlazorEnterprise.Core.Dtos;
using BlazorEnterprise.Core.Events.Imports;
using BlazorEnterprise.Core.Security;
using BlazorEnterprise.Core.Storage;
using BlazorEnterprise.Jobs.Abstractions;
using BlazorEnterprise.Jobs.FileImports.Configuration;
using BlazorEnterprise.Jobs.FileImports.Staging;
using BlazorEnterprise.Persistence.Context;
using BlazorEnterprise.Shared.Common;
using BlazorEnterprise.Shared.Contracts.Engine.Client;
using BlazorEnterprise.Shared.Contracts.Engine.Transforms;
using BlazorEnterprise.Shared.DataListTypes;
using BlazorEnterprise.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlazorEnterprise.Jobs.FileImports;

/// <summary>
/// Generic batch worker handling FileImportBatchJobEvent.
/// Executes the Hybrid Canonical Batch Processing Pipeline:
/// 1. Orders files by manifest DependsOn dependencies.
/// 2. Stages validated rows into the universal staging.StagedFileImports table using ILocalBatchStagerResolver.
/// 3. Compresses staged JSON chunks with Gzip and dispatches them to the stateless Cloud API (/api/v1/transforms/process-batch).
/// 4. Enforces all-or-nothing atomicity and commits processed domain rows (including optional byte[] EncryptedPayloadBytes) to PostgreSQL.
/// </summary>
public class GenericFileImportBatchJobHandler : IBatchJobHandler<FileImportBatchJobEvent>
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly ITenantEncryptionService _encryptionService;
    private readonly ITenantBlobStorageService _blobStorageService;
    private readonly INotifyService _notificationService;
    private readonly IJobEventPublisher _eventPublisher;
    private readonly IFileTemplateConfigRepository? _templateRepository;
    private readonly ILocalBatchStagerResolver? _batchStagerResolver;
    private readonly IEngineClient? _engineClient;
    private readonly IEnumerable<BlazorEnterprise.Jobs.FileImports.Committers.IBatchDomainCommitter> _domainCommitters;
    private readonly ILogger<GenericFileImportBatchJobHandler> _logger;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, FileTemplateConfig?> _templateCache = new(StringComparer.OrdinalIgnoreCase);

    public GenericFileImportBatchJobHandler(
        IDbContextFactory<AppDbContext> dbFactory,
        ITenantEncryptionService encryptionService,
        ITenantBlobStorageService blobStorageService,
        INotifyService notificationService,
        IJobEventPublisher eventPublisher,
        ILogger<GenericFileImportBatchJobHandler> logger,
        IFileTemplateConfigRepository? templateRepository = null,
        ILocalBatchStagerResolver? batchStagerResolver = null,
        IEngineClient? engineClient = null,
        IEnumerable<BlazorEnterprise.Jobs.FileImports.Committers.IBatchDomainCommitter>? domainCommitters = null)
    {
        _dbFactory = dbFactory;
        _encryptionService = encryptionService;
        _blobStorageService = blobStorageService;
        _notificationService = notificationService;
        _eventPublisher = eventPublisher;
        _logger = logger;
        _templateRepository = templateRepository;
        _batchStagerResolver = batchStagerResolver;
        _engineClient = engineClient;
        _domainCommitters = domainCommitters ?? [];
    }

    public async Task HandleAsync(FileImportBatchJobEvent jobEvent, CancellationToken cancellationToken)
    {
        await using var _dbContext = await _dbFactory.CreateDbContextAsync(cancellationToken);
        _logger.LogInformation("GenericFileImportBatchJobHandler starting for ImportId={ImportId} (CorrelationId={CorrelationId})",
            jobEvent.ImportId, jobEvent.CorrelationId);

        var files = await _dbContext.ImportFiles
            .Where(f => f.TenantId == jobEvent.TenantId && f.ImportId == jobEvent.ImportId && !f.IsDeleted)
            .OrderBy(f => f.Created)
            .ToListAsync(cancellationToken);

        if (files.Count == 0)
        {
            _logger.LogWarning("No ImportFileEntity records found for batch {ImportId} and tenant {TenantId}. Aborting.", jobEvent.ImportId, jobEvent.TenantId);
            return;
        }

        // Sort files topologically by DependsOn manifest order if template configs are available
        var orderedFiles = await OrderFilesByDependenciesAsync(files, cancellationToken);

        _logger.LogInformation("Batch {ImportId} contains {Count} file(s) to process for tenant {TenantId}.", jobEvent.ImportId, orderedFiles.Count, jobEvent.TenantId);

        foreach (var file in orderedFiles)
        {
            if (file.TenantId != jobEvent.TenantId)
            {
                _logger.LogCritical("Zero-Trust Security Violation: ImportFile {FileId} belongs to tenant '{FileTenantId}' but batch job was triggered for tenant '{JobTenantId}'. Aborting batch execution immediately.",
                    file.Id, file.TenantId, jobEvent.TenantId);

                throw new InvalidOperationException($"Zero-Trust Security Violation: Cross-tenant data access detected for file {file.Id}. Execution halted.");
            }

            using var scope = _logger.BeginScope(new Dictionary<string, object>
            {
                ["FileType"] = file.FileType.ToString(),
                ["FileImportId"] = file.Id,
                ["BatchId"] = file.ImportId
            });

            await ProcessSingleFileAsync(file, jobEvent, cancellationToken);
        }

        _logger.LogInformation("Finished processing all {Count} files for Batch {ImportId}.", orderedFiles.Count, jobEvent.ImportId);
    }

    private async Task<FileTemplateConfig?> GetTemplateConfigCachedAsync(string fileType, CancellationToken ct)
    {
        if (_templateRepository == null) return null;
        if (_templateCache.TryGetValue(fileType, out var cached))
        {
            return cached;
        }
        var config = await _templateRepository.GetConfigAsync(fileType, ct);
        _templateCache[fileType] = config;
        return config;
    }

    private async Task<List<ImportFileEntity>> OrderFilesByDependenciesAsync(List<ImportFileEntity> files, CancellationToken ct)
    {
        if (_templateRepository == null || files.Count <= 1)
        {
            return files;
        }

        var result = new List<ImportFileEntity>(files.Count);
        var visited = new HashSet<Guid>();
        var visiting = new HashSet<Guid>();

        async Task Visit(ImportFileEntity file)
        {
            if (visited.Contains(file.Id)) return;
            if (!visiting.Add(file.Id)) return; // Guard against circular dependency in config

            var template = await GetTemplateConfigCachedAsync(file.FileType.ToString(), ct);
            if (template?.DependsOn is { Count: > 0 })
            {
                foreach (var depType in template.DependsOn)
                {
                    var predecessors = files.Where(f =>
                        string.Equals(f.FileType.ToString(), depType, StringComparison.OrdinalIgnoreCase));
                    foreach (var pred in predecessors)
                    {
                        await Visit(pred);
                    }
                }
            }

            visiting.Remove(file.Id);
            visited.Add(file.Id);
            result.Add(file);
        }

        foreach (var file in files)
        {
            await Visit(file);
        }

        return result;
    }

    private async Task ProcessSingleFileAsync(
        ImportFileEntity file,
        FileImportBatchJobEvent jobEvent,
        CancellationToken ct)
    {
        await using var _dbContext = await _dbFactory.CreateDbContextAsync(ct);
        _logger.LogInformation("--- Starting import execution for file '{FileName}' ({FileId}, Type={FileType}) in Batch {ImportId} ---",
            file.OriginalFileName, file.Id, file.FileType, file.ImportId);

        try
        {
            if (file.FileType.IsWordDocument())
            {
                _logger.LogInformation(
                    "Skipping tabular batch staging for Word document file '{FileName}' ({FileId}, Type={FileType}).",
                    file.OriginalFileName, file.Id, file.FileType);
                return;
            }

            var templateConfig = await GetTemplateConfigCachedAsync(file.FileType.ToString(), ct);
            if (templateConfig == null || _batchStagerResolver == null || _engineClient == null)
            {
                var errorMsg = $"No declarative FileTemplateConfig or Canonical Batch Stager registered for file type '{file.FileType}'.";
                _logger.LogError(errorMsg);

                file.Status = ImportStatusEnum.ValidationFailed;
                file.StepStage = "ValidationFailed";
                file.ErrorMessage = errorMsg;
                file.ValidationErrorsJson = JsonSerializer.Serialize(new[]
                {
                    new FileValidationError("System", 0, "FileType", errorMsg, file.FileType.ToString())
                });
                file.ProcessedAtUtc = DateTime.UtcNow;
                _dbContext.ImportFiles.Update(file);
                _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

                await SendNotificationAsync(file, "Import Failed", errorMsg, NotificationSeverityEnum.Error, ct);
                return;
            }

            await ProcessHybridCanonicalPipelineAsync(file, templateConfig, jobEvent, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error processing file '{FileName}' ({FileId})", file.OriginalFileName, file.Id);

            file.Status = ImportStatusEnum.ProcessingFailed;
            file.StepStage = "Failed";
            file.ErrorMessage = $"Unhandled pipeline error: {ex.Message}";
            file.ProcessedAtUtc = DateTime.UtcNow;
            _dbContext.ImportFiles.Update(file);
            _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

            await SendNotificationAsync(
                file,
                title: "File Processing Error",
                message: $"File '{file.OriginalFileName}' failed due to an unexpected error: {ex.Message}",
                severity: NotificationSeverityEnum.Error,
                ct);
        }
    }

    private async Task ProcessHybridCanonicalPipelineAsync(
        ImportFileEntity file,
        FileTemplateConfig templateConfig,
        FileImportBatchJobEvent jobEvent,
        CancellationToken ct)
    {
        await using var _dbContext = await _dbFactory.CreateDbContextAsync(ct);
        var canonicalStager = _batchStagerResolver!.ResolveStager(templateConfig);

        // 1. Download & Decrypt Stream Locally
        using var encryptedStream = await _blobStorageService.DownloadBlobAsync(file.BlobUri, ct);
        using var decryptedStream = await _encryptionService.DecryptStreamAsync(encryptedStream, file.TenantId.ToString(), ct);

        // 2. Local Schema Validation & Universal JSON Staging (staging.StagedFileImports)
        _logger.LogInformation(
            "Executing Hybrid Canonical Staging (Strategy='{Strategy}') for '{FileName}'",
            canonicalStager.StrategyName, file.OriginalFileName);

        var stageOutcome = await canonicalStager.ValidateAndStageCanonicalJsonAsync(file, decryptedStream, templateConfig, ct);
        if (!stageOutcome.IsSuccess)
        {
            var errorSummary = stageOutcome.Error ?? "Local schema validation failed.";
            _logger.LogWarning("Hybrid Canonical Staging failed for '{FileName}': {Error}", file.OriginalFileName, errorSummary);

            file.Status = ImportStatusEnum.ValidationFailed;
            file.StepStage = "ValidationFailed";
            file.ErrorMessage = errorSummary;
            file.ErrorRowsCount = 1;
            file.ProcessedAtUtc = DateTime.UtcNow;
            _dbContext.ImportFiles.Update(file);
            _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

            await _eventPublisher.PublishAsync(new FileStagingCompletedJobEvent(
                file.Id,
                IsSuccess: false,
                StagedCount: 0,
                ErrorMessage: errorSummary,
                TenantId: file.TenantId,
                CorrelationId: jobEvent.CorrelationId,
                SenderOrigin: jobEvent.SenderOrigin,
                SenderUserId: jobEvent.SenderUserId,
                SenderUserEmail: jobEvent.SenderUserEmail,
                ParentExecutionId: jobEvent.EventId), ct);

            await SendNotificationAsync(
                file,
                title: "File Validation / Staging Failed",
                message: $"File '{file.OriginalFileName}' failed validation: {errorSummary}",
                severity: NotificationSeverityEnum.Warning,
                ct);

            return;
        }

        file.Status = ImportStatusEnum.StagingSuccess;
        file.StepStage = "Staged";
        file.TotalRowsCount = stageOutcome.Value;
        file.ValidRowsCount = stageOutcome.Value;
        file.ErrorRowsCount = 0;
        _dbContext.ImportFiles.Update(file);
        _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

        await _eventPublisher.PublishAsync(new FileStagingCompletedJobEvent(
            file.Id,
            IsSuccess: true,
            StagedCount: stageOutcome.Value,
            ErrorMessage: null,
            TenantId: file.TenantId,
            CorrelationId: jobEvent.CorrelationId,
            SenderOrigin: jobEvent.SenderOrigin,
            SenderUserId: jobEvent.SenderUserId,
            SenderUserEmail: jobEvent.SenderUserEmail,
            ParentExecutionId: jobEvent.EventId), ct);

        // 2b. Stage 2a handoff for ScanFindings (.docx): trigger AI/Document Parsing from staging.StagedFileImports
        if (file.FileType == ImportFileTypeEnum.ScanFindings)
        {
            await _eventPublisher.PublishAsync(new BlazorEnterprise.Core.Events.DocumentParsing.DocumentParsingJobEvent(
                ImportFileId: file.Id,
                ProjectId: file.ProjectId,
                ExpectedDocumentType: "Auto",
                TenantId: file.TenantId,
                CorrelationId: jobEvent.CorrelationId,
                SenderOrigin: jobEvent.SenderOrigin,
                SenderUserId: jobEvent.SenderUserId,
                SenderUserEmail: jobEvent.SenderUserEmail), ct);
            return;
        }

        // 3. Dispatch Unprocessed Staged Chunks to Stateless Cloud API (All-or-Nothing Atomicity)
        var stagedChunks = await _dbContext.StagedFileImports
            .Where(s => s.TenantId == file.TenantId && s.ImportFileId == file.Id && !s.IsProcessed)
            .ToListAsync(ct);

        // Pre-API Generic Schema Validation on raw {"Lines": [...]} payloads
        var preApiErrors = new List<BlazorEnterprise.Shared.Models.FileValidationError>();
        foreach (var chunk in stagedChunks)
        {
            if (string.IsNullOrWhiteSpace(chunk.PayloadJson)) continue;
            using var doc = System.Text.Json.JsonDocument.Parse(chunk.PayloadJson);
            if (doc.RootElement.TryGetProperty("Lines", out var linesElem) && linesElem.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                var lines = linesElem.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
                var parsed = BlazorEnterprise.Shared.Validation.StagedSchemaValidator.ParseDelimitedLines(lines);
                var sheetCfg = templateConfig.Sheets?.FirstOrDefault(s => string.Equals(s.Name, chunk.SheetName, StringComparison.OrdinalIgnoreCase))
                    ?? templateConfig.Sheets?.FirstOrDefault();
                var cols = sheetCfg?.Columns is { Count: > 0 } sc ? sc : templateConfig.Columns;
                if (cols is { Count: > 0 })
                {
                    var rule = new BlazorEnterprise.Shared.Validation.StagedSchemaValidator.SchemaSheetRule(
                        chunk.SheetName,
                        sheetCfg?.Required ?? true,
                        cols.Select(c => new BlazorEnterprise.Shared.Validation.StagedSchemaValidator.SchemaColumnRule(c.Name, c.Required, c.DataType)).ToList());
                    var res = BlazorEnterprise.Shared.Validation.StagedSchemaValidator.ValidateTabularSheet(chunk.SheetName, parsed.Headers, parsed.Rows, rule);
                    preApiErrors.AddRange(res.Errors);
                }
            }
        }

        if (preApiErrors.Count > 0)
        {
            var errSummary = $"Pre-API generic schema validation failed with {preApiErrors.Count} error(s).";
            file.Status = ImportStatusEnum.ValidationFailed;
            file.StepStage = "ValidationFailed";
            file.ErrorMessage = errSummary;
            file.ValidationErrorsJson = System.Text.Json.JsonSerializer.Serialize(preApiErrors);
            file.ErrorRowsCount = preApiErrors.Count;
            file.ProcessedAtUtc = DateTime.UtcNow;
            _dbContext.ImportFiles.Update(file);
            _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }
            await SendNotificationAsync(file, title: "File Validation Failed", message: errSummary, severity: NotificationSeverityEnum.Warning, ct);
            return;
        }

        var sheetOrder = (templateConfig.Sheets ?? [])
            .Select((s, idx) => new { s.Name, idx })
            .ToDictionary(x => x.Name, x => x.idx, StringComparer.OrdinalIgnoreCase);

        var orderedChunks = stagedChunks
            .OrderBy(s => sheetOrder.TryGetValue(s.SheetName, out var idx) ? idx : int.MaxValue)
            .ThenBy(s => s.ChunkIndex)
            .ToList();

        var allProcessedRows = new List<ProcessedDomainRowDto>();

        var allCloudErrors = new List<FileValidationError>();

        foreach (var chunk in orderedChunks)
        {
            chunk.Status = "Processing";
            var compressedBytes = PayloadEncryptionUtility.CompressGzip(chunk.PayloadJson);

            var batchReq = new ProcessBatchReqDto(
                TenantId: file.TenantId,
                ImportId: file.ImportId,
                ImportFileId: file.Id,
                FileType: chunk.FileType,
                ChunkIndex: chunk.ChunkIndex,
                TotalChunks: chunk.TotalChunks,
                IsLastChunk: chunk.ChunkIndex == chunk.TotalChunks,
                HeaderMap: new Dictionary<string, string>(),
                Rows: [],
                CompressedChunkBytes: compressedBytes);

            Result<ProcessBatchRespDto> engineResult;
            try
            {
                engineResult = await _engineClient!.ProcessStagedBatchAsync(batchReq, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var safeErr = $"Cloud API call failed or timed out for chunk {chunk.ChunkIndex}/{chunk.TotalChunks}. Reference ID: {jobEvent.CorrelationId}";
                _logger.LogError(ex, "Cloud API call failed for FileId={FileId}, Chunk={ChunkIndex}/{TotalChunks}. CorrelationId: {CorrelationId}",
                    file.Id, chunk.ChunkIndex, chunk.TotalChunks, jobEvent.CorrelationId);
                chunk.Status = "Failed";
                chunk.ErrorMessage = safeErr;
                chunk.ProcessedAtUtc = DateTime.UtcNow;
                allCloudErrors.Add(new FileValidationError(chunk.SheetName, 0, "CloudApi", safeErr));
                break;
            }

            // Zero-Trust Response Verification
            if (engineResult.IsSuccess && engineResult.Data != null && engineResult.Data.TenantId != file.TenantId)
            {
                _logger.LogCritical("Zero-Trust Security Violation: Cloud API response TenantId '{RespTenant}' does not match File TenantId '{FileTenant}'. Halting immediately.",
                    engineResult.Data.TenantId, file.TenantId);
                chunk.Status = "Failed";
                chunk.ErrorMessage = "Zero-Trust Security Violation: Response tenant identity mismatch.";
                chunk.ProcessedAtUtc = DateTime.UtcNow;
                allCloudErrors.Add(new FileValidationError("Security", 0, "TenantId", chunk.ErrorMessage));
                break;
            }

            if (!engineResult.IsSuccess || engineResult.Data == null || !engineResult.Data.IsSuccess)
            {
                var chunkErrors = engineResult.Data?.Errors ?? [];
                allCloudErrors.AddRange(chunkErrors);

                var firstError = chunkErrors.FirstOrDefault()?.ErrorMessage
                    ?? engineResult.Error
                    ?? engineResult.Data?.ErrorMessage
                    ?? $"Cloud batch processing rejected chunk {chunk.ChunkIndex}/{chunk.TotalChunks}.";

                chunk.Status = "Failed";
                chunk.ErrorMessage = firstError;
                chunk.ProcessedAtUtc = DateTime.UtcNow;
                if (allCloudErrors.Count == 0)
                {
                    allCloudErrors.Add(new FileValidationError(chunk.SheetName, 0, "CloudApi", firstError));
                }

                _logger.LogWarning("Cloud processing rejected chunk {ChunkIndex}/{TotalChunks} for file '{FileName}': {Error}",
                    chunk.ChunkIndex, chunk.TotalChunks, file.OriginalFileName, firstError);
                break;
            }

            allProcessedRows.AddRange(engineResult.Data.ProcessedRows);
        }

        // Strict All-or-Nothing Atomicity Across All Chunks: If any error occurred, abort and commit 0 rows
        if (allCloudErrors.Count > 0)
        {
            var firstError = allCloudErrors.FirstOrDefault()?.ErrorMessage ?? "Cloud batch processing rejected the file.";
            _logger.LogError("Batch processing failed with {ErrorCount} total error(s) for file '{FileName}' (FileId={FileId}). Enforcing All-or-Nothing rollback.",
                allCloudErrors.Count, file.OriginalFileName, file.Id);

            foreach (var c in orderedChunks)
            {
                c.IsProcessed = false;
                c.Status = "Failed";
                c.ErrorMessage = firstError;
            }

            file.Status = ImportStatusEnum.ProcessingFailed;
            file.StepStage = "ProcessingFailed";
            file.ErrorMessage = $"Batch processing rejected with {allCloudErrors.Count} error(s): {firstError}";
            file.ErrorRowsCount = allCloudErrors.Count;
            file.ValidationErrorsJson = JsonDefaults.ToJson(allCloudErrors);
            file.ProcessedAtUtc = DateTime.UtcNow;
            _dbContext.ImportFiles.Update(file);
            _dbContext.StagedFileImports.UpdateRange(orderedChunks);
            _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

            await _eventPublisher.PublishAsync(new FileProcessingCompletedJobEvent(
                file.Id,
                IsSuccess: false,
                ProcessedCount: 0,
                ErrorMessage: file.ErrorMessage,
                TenantId: file.TenantId,
                CorrelationId: jobEvent.CorrelationId,
                SenderOrigin: jobEvent.SenderOrigin,
                SenderUserId: jobEvent.SenderUserId,
                SenderUserEmail: jobEvent.SenderUserEmail,
                ParentExecutionId: jobEvent.EventId), ct);

            await SendNotificationAsync(
                file,
                title: "Domain Processing Failed",
                message: $"File '{file.OriginalFileName}' failed during cloud batch processing: {firstError}",
                severity: NotificationSeverityEnum.Error,
                ct);

            return;
        }

        // 4. Atomic Commit of All Processed Domain Rows via Pluggable IBatchDomainCommitter
        var entityGroups = allProcessedRows
            .GroupBy(r => r.TargetEntityName, StringComparer.OrdinalIgnoreCase);

        foreach (var group in entityGroups)
        {
            var targetEntity = group.Key;
            var committer = _domainCommitters.FirstOrDefault(c => c.CanCommit(targetEntity));

            if (committer == null)
            {
                var missingCommitterMsg = $"No registered IBatchDomainCommitter found for TargetEntity '{targetEntity}'.";
                _logger.LogError(missingCommitterMsg);

                foreach (var c in orderedChunks)
                {
                    c.IsProcessed = false;
                    c.Status = "Failed";
                    c.ErrorMessage = missingCommitterMsg;
                }

                file.Status = ImportStatusEnum.ProcessingFailed;
                file.StepStage = "ProcessingFailed";
                file.ErrorMessage = missingCommitterMsg;
                file.ProcessedAtUtc = DateTime.UtcNow;
                _dbContext.ImportFiles.Update(file);
                _dbContext.StagedFileImports.UpdateRange(orderedChunks);
                _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

                await SendNotificationAsync(file, "Commit Failed", missingCommitterMsg, NotificationSeverityEnum.Error, ct);
                return;
            }

            var commitResult = await committer.CommitProcessedRowsAsync(file, group.ToList(), jobEvent, ct);
            if (!commitResult.IsSuccess)
            {
                var commitErrMsg = commitResult.Error ?? $"Failed to commit records for entity '{targetEntity}'.";
                _logger.LogError("IBatchDomainCommitter failed for '{TargetEntity}': {Error}", targetEntity, commitErrMsg);

                foreach (var c in orderedChunks)
                {
                    c.IsProcessed = false;
                    c.Status = "Failed";
                    c.ErrorMessage = commitErrMsg;
                }

                file.Status = ImportStatusEnum.ProcessingFailed;
                file.StepStage = "ProcessingFailed";
                file.ErrorMessage = commitErrMsg;
                file.ProcessedAtUtc = DateTime.UtcNow;
                _dbContext.ImportFiles.Update(file);
                _dbContext.StagedFileImports.UpdateRange(orderedChunks);
                _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

                await _eventPublisher.PublishAsync(new FileProcessingCompletedJobEvent(
                    file.Id,
                    IsSuccess: false,
                    ProcessedCount: 0,
                    ErrorMessage: commitErrMsg,
                    TenantId: file.TenantId,
                    CorrelationId: jobEvent.CorrelationId,
                    SenderOrigin: jobEvent.SenderOrigin,
                    SenderUserId: jobEvent.SenderUserId,
                    SenderUserEmail: jobEvent.SenderUserEmail,
                    ParentExecutionId: jobEvent.EventId), ct);

                await SendNotificationAsync(file, "Commit Failed", commitErrMsg, NotificationSeverityEnum.Error, ct);
                return;
            }
        }

        var nowUtc = DateTime.UtcNow;
        foreach (var chunk in orderedChunks)
        {
            chunk.IsProcessed = true;
            chunk.Status = "Processed";
            chunk.ProcessedAtUtc = nowUtc;
            chunk.ErrorMessage = null;
        }

        file.Status = ImportStatusEnum.Completed;
        file.StepStage = "Completed";
        file.ValidRowsCount = allProcessedRows.Count;
        file.ProcessedAtUtc = nowUtc;

        _dbContext.ImportFiles.Update(file);
        _dbContext.StagedFileImports.UpdateRange(orderedChunks);
        _dbContext.IsTransactionScopeCommitAuthorized = true; try { await _dbContext.SaveChangesAsync(ct); } finally { _dbContext.IsTransactionScopeCommitAuthorized = false; }

        await _eventPublisher.PublishAsync(new FileProcessingCompletedJobEvent(
            file.Id,
            IsSuccess: true,
            ProcessedCount: allProcessedRows.Count,
            ErrorMessage: null,
            TenantId: file.TenantId,
            CorrelationId: jobEvent.CorrelationId,
            SenderOrigin: jobEvent.SenderOrigin,
            SenderUserId: jobEvent.SenderUserId,
            SenderUserEmail: jobEvent.SenderUserEmail,
            ParentExecutionId: jobEvent.EventId), ct);

        await SendNotificationAsync(
            file,
            title: "File Import Completed",
            message: $"File '{file.OriginalFileName}' successfully processed. {allProcessedRows.Count} records committed to project.",
            severity: NotificationSeverityEnum.Success,
            ct);
    }

    private async Task SendNotificationAsync(
        ImportFileEntity file,
        string title,
        string message,
        NotificationSeverityEnum severity,
        CancellationToken ct)
    {
        try
        {
            var uploader = file.CreatedBy;
            if (string.IsNullOrWhiteSpace(uploader)) return;

            var request = new SendNotificationReqDto
            {
                Category = NotificationCategoryEnum.Generic,
                Severity = severity,
                Title = title,
                Message = message,
                ProjectId = file.ProjectId ?? Guid.Empty,
                UserId = uploader,
                LinkUrl = "/imports",
                Channels = NotificationChannelsEnum.InApp
            };

            await _notificationService.SendAsync(request, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send notification for file {ImportFileId}", file.Id);
        }
    }
}
