// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Calendar;
using BlazorEnterprise.Persistence.Context;
using BlazorEnterprise.Persistence.Interceptors;
using BlazorEnterprise.Persistence.Services.Versioning;
using BlazorEnterprise.Shared.DataListTypes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BlazorEnterprise.Persistence.Tests.Versioning;

public class VersioningServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.CreateVersion7();
    private readonly Guid _programId = Guid.CreateVersion7();
    private readonly SqliteConnection _connection;

    public VersioningServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:;Foreign Keys=False");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    private (AppDbContext Context, VersioningService Service, DateTime TestTime) CreateHarness()
    {
        var mockTenant = new Mock<ITenantContext>();
        mockTenant.Setup(t => t.TenantId).Returns(_tenantId);
        mockTenant.Setup(t => t.HasActiveTenant).Returns(true);
        mockTenant.Setup(t => t.IsRootTenant).Returns(false);

        var mockUser = new Mock<ICurrentUser>();
        mockUser.Setup(u => u.UserId).Returns("usr_pm");
        mockUser.Setup(u => u.Email).Returns("pm@example.com");
        mockUser.Setup(u => u.IsAuthenticated).Returns(true);

        var testTime = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
        var mockTime = new Mock<IDateTimeProvider>();
        mockTime.Setup(t => t.UtcNow).Returns(testTime);
        mockTime.Setup(t => t.Now).Returns(testTime);

        var interceptor = new AuditableEntityInterceptor();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptor)
            .Options;

        var dbFactoryMock = new Mock<IDbContextFactory<AppDbContext>>();
        dbFactoryMock.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new AppDbContext(options, mockTime.Object, mockTenant.Object, mockUser.Object));

        var adapters = new IPersistenceVersionedEntityAdapter[]
        {
            new CalendarVersionedEntityAdapter(
                new DefaultJsonEntityMatcher<CalendarEntity>(),
                new DefaultJsonEntityCopier<CalendarEntity>())
        };

        var service = new VersioningService(
            dbFactoryMock.Object,
            new JsonMergeProfileProvider(),
            adapters,
            mockUser.Object,
            mockTime.Object,
            NullLogger<VersioningService>.Instance);

        var context = new AppDbContext(options, mockTime.Object, mockTenant.Object, mockUser.Object);
        context.Database.EnsureCreated();
        return (context, service, testTime);
    }

    [Fact]
    public async Task CreateDraftAsync_EnforcesOnlyOneOpenDraftPerScope()
    {
        var (_, service, _) = CreateHarness();

        var first = await service.CreateDraftAsync(
            _tenantId, VersionedFeatureTypeEnum.ProgramCalendar, TaskLevelEnum.Program,
            VersionedSourceEnum.UserEdit, "Draft 1", programId: _programId);
        first.Succeeded.Should().BeTrue();

        var second = await service.CreateDraftAsync(
            _tenantId, VersionedFeatureTypeEnum.ProgramCalendar, TaskLevelEnum.Program,
            VersionedSourceEnum.UserEdit, "Draft 2", programId: _programId);
        second.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task FinalizeDraftAsync_OverwriteAll_PreservesIgnoredFieldsAndMarksMissingRowsAndSets4YearRetention()
    {
        var (context, service, testTime) = CreateHarness();

        var liveExisting = new CalendarEntity
        {
            Id = Guid.CreateVersion7(),
            TenantId = _tenantId,
            ProgramId = _programId,
            Title = "Phase 1",
            StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            EntryType = CalendarEntryTypeEnum.Timeline,
            Status = CalendarEntryStatusEnum.Scheduled,
            Comments = "User-owned internal note that MUST NOT be overwritten"
        };
        var liveMissing = new CalendarEntity
        {
            Id = Guid.CreateVersion7(),
            TenantId = _tenantId,
            ProgramId = _programId,
            Title = "Phase Removed From Import",
            StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
            EntryType = CalendarEntryTypeEnum.Timeline,
            Status = CalendarEntryStatusEnum.Scheduled
        };
        context.Calendars.AddRange(liveExisting, liveMissing);
        context.IsTransactionScopeCommitAuthorized = true;
        await context.SaveChangesAsync();

        var importRows = new List<DraftRowInputDto>
        {
            new()
            {
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    Title = "Phase 1",
                    EntryType = "Timeline",
                    StartDate = "2026-01-15T00:00:00Z",
                    EndDate = "2026-02-15T00:00:00Z",
                    Status = "Confirmed",
                    Comments = "Attempted overwrite from import"
                })
            }
        };

        var draftResult = await service.CreateDraftAsync(
            _tenantId, VersionedFeatureTypeEnum.ProgramCalendar, TaskLevelEnum.Program,
            VersionedSourceEnum.FileImport, "Import v1", importRows, programId: _programId);

        draftResult.Succeeded.Should().BeTrue();
        draftResult.Data!.ModifiedCount.Should().Be(1);
        draftResult.Data.MissingCount.Should().Be(1);

        var finalize = await service.FinalizeDraftAsync(draftResult.Data.Id, MergeModeEnum.OverwriteAll);
        finalize.Succeeded.Should().BeTrue();

        var updatedLive = await context.Calendars.AsNoTracking().FirstAsync(c => c.Id == liveExisting.Id);
        updatedLive.StartDate.Date.Should().Be(new DateTime(2026, 1, 15));
        updatedLive.Status.Should().Be(CalendarEntryStatusEnum.Confirmed);
        updatedLive.Comments.Should().Be("User-owned internal note that MUST NOT be overwritten");

        // Missing row is preserved (never auto-deleted)
        var stillExists = await context.Calendars.AsNoTracking().AnyAsync(c => c.Id == liveMissing.Id && !c.IsDeleted);
        stillExists.Should().BeTrue();

        // 4-year retention set
        var header = await context.VersionedHeaders.AsNoTracking().FirstAsync(h => h.Id == draftResult.Data.Id);
        header.Status.Should().Be(VersionedHeaderStatusEnum.Finalized);
        header.RetentionUntilUtc.Should().Be(testTime.AddYears(4));
    }

    [Fact]
    public async Task CompareVersionsAsync_BetweenTwoFinalizedVersions_DetectsAddedModifiedAndExportsMarkdown()
    {
        var (_, service, _) = CreateHarness();

        var v1Rows = new List<DraftRowInputDto>
        {
            new()
            {
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    Title = "Phase 1",
                    EntryType = "Timeline",
                    StartDate = "2026-01-01T00:00:00Z",
                    EndDate = "2026-02-01T00:00:00Z",
                    Status = "Scheduled"
                })
            }
        };

        var v1 = await service.CreateDraftAsync(
            _tenantId, VersionedFeatureTypeEnum.ProgramCalendar, TaskLevelEnum.Program,
            VersionedSourceEnum.FileImport, "Import v1", v1Rows, programId: _programId);
        (await service.FinalizeDraftAsync(v1.Data!.Id, MergeModeEnum.OverwriteAll)).Succeeded.Should().BeTrue();

        var v2Rows = new List<DraftRowInputDto>
        {
            new()
            {
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    Title = "Phase 1",
                    EntryType = "Timeline",
                    StartDate = "2026-01-10T00:00:00Z",
                    EndDate = "2026-02-01T00:00:00Z",
                    Status = "Confirmed"
                })
            },
            new()
            {
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    Title = "Phase 2",
                    EntryType = "Timeline",
                    StartDate = "2026-03-01T00:00:00Z",
                    EndDate = "2026-04-01T00:00:00Z",
                    Status = "New"
                })
            }
        };

        var v2 = await service.CreateDraftAsync(
            _tenantId, VersionedFeatureTypeEnum.ProgramCalendar, TaskLevelEnum.Program,
            VersionedSourceEnum.FileImport, "Import v2", v2Rows, programId: _programId);
        (await service.FinalizeDraftAsync(v2.Data!.Id, MergeModeEnum.OverwriteAll)).Succeeded.Should().BeTrue();

        var comparison = await service.CompareVersionsAsync(v1.Data.Id, v2.Data.Id);
        comparison.Succeeded.Should().BeTrue();
        comparison.Data!.ModifiedCount.Should().Be(1);
        comparison.Data.AddedCount.Should().Be(1);

        var markdown = await service.ExportComparisonMarkdownAsync(v1.Data.Id, v2.Data.Id);
        markdown.Succeeded.Should().BeTrue();
        markdown.Data.Should().Contain("# Version Comparison Report");
        markdown.Data.Should().Contain("Phase 1");
        markdown.Data.Should().Contain("Phase 2");
    }
}
