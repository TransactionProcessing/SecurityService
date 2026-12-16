using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using TransactionProcessing.Pagination;

namespace SecurityService.UnitTests.Pagination;

public sealed class PaginationTests
{
    [Fact]
    public void Validate_UsesDefaultsAndRejectsInvalidValues()
    {
        var defaults = new PaginationRequest();
        defaults.Page.ShouldBe(1);
        defaults.PageSize.ShouldBe(50);
        defaults.Validate().ShouldBeNull();
        new PaginationRequest(0, 1).Validate().ShouldNotBeNull();
        new PaginationRequest(1, 0).Validate().ShouldNotBeNull();
        new PaginationRequest(1, 201).Validate().ShouldNotBeNull();
        new PaginationRequest(int.MaxValue, 2).Validate().ShouldNotBeNull();
        new PaginationRequest(1, 300).Validate(new PaginationOptions(300)).ShouldBeNull();
    }

    [Fact]
    public async Task Paginate_UsesOrderedFilteredRelationalQuery()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var db = new TestContext(options);
        await db.Database.EnsureCreatedAsync();
        db.Entries.AddRange(Enumerable.Range(1, 8).Select(i => new Entry { Id = i, Group = i == 8 ? 0 : 1 }));
        await db.SaveChangesAsync();

        Task<PagedResponse<Entry>> Page(int page) => db.Entries.AsNoTracking().Where(e => e.Group == 1)
            .OrderBy(e => e.Group).ThenBy(e => e.Id).Paginate(new(page, 3));

        var first = await Page(1);
        first.Items.Select(e => e.Id).ShouldBe(new[] { 1, 2, 3 });
        first.TotalCount.ShouldBe(7);
        first.TotalPages.ShouldBe(3);
        (await Page(2)).Items.Select(e => e.Id).ShouldBe(new[] { 4, 5, 6 });
        (await Page(3)).Items.Select(e => e.Id).ShouldBe(new[] { 7 });
        (await Page(4)).Items.ShouldBeEmpty();
        var projected = await db.Entries.Where(e => e.Group == 1).OrderBy(e => e.Id)
            .Paginate(new(2, 3), e => e.Id);
        projected.Items.ShouldBe(new[] { 4, 5, 6 });
        var empty = await db.Entries.Where(e => e.Group == 2).OrderBy(e => e.Id).Paginate(new());
        empty.Items.ShouldBeEmpty();
        empty.TotalPages.ShouldBe(0);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => db.Entries.OrderBy(e => e.Id).Paginate(new(0, 1)));
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : DbContext(options)
    {
        public DbSet<Entry> Entries => Set<Entry>();
    }

    private sealed class Entry
    {
        public int Id { get; set; }
        public int Group { get; set; }
    }
}
