using FluentAssertions;
using oTelIntel.Data;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data.Contracts;

/// <summary>
/// Behaviour every <see cref="IApplicationRepository"/> must have, whichever database is behind it.
/// Each storage provider runs these same tests through a subclass.
/// </summary>
public abstract class ApplicationRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    private IApplicationRepository Sut => Db.Applications;

    private Application InsertAndGet(string name, string description = "", bool isActive = true)
    {
        Sut.Insert(new Application { Name = name, Description = description, IsActive = isActive });
        return Sut.GetAll().Single(a => a.Name == name);
    }

    [SkippableFact]
    public void Insert_ThenGetById_RoundTripsAllFields()
    {
        var inserted = InsertAndGet("Payments", "Card processing", isActive: false);

        Sut.GetById(inserted.Id).Should().BeEquivalentTo(new Application
        {
            Id = inserted.Id, Name = "Payments", Description = "Card processing", IsActive = false
        });
    }

    [SkippableFact]
    public void GetById_WhenMissing_ReturnsNull()
    {
        Sut.GetById(int.MaxValue).Should().BeNull();
    }

    [SkippableFact]
    public void GetAll_WhenEmpty_ReturnsEmpty()
    {
        Sut.GetAll().Should().BeEmpty();
    }

    [SkippableFact]
    public void GetAll_OrdersByNameIgnoringCase()
    {
        // Byte order would put "Beta" before "alpha". Users expect alphabetical.
        InsertAndGet("Beta");
        InsertAndGet("alpha");
        InsertAndGet("Charlie");

        Sut.GetAll().Select(a => a.Name).Should().Equal("alpha", "Beta", "Charlie");
    }

    [SkippableFact]
    public void Update_ChangesAllFields()
    {
        var app = InsertAndGet("Old", "old description", isActive: true);

        Sut.Update(new Application { Id = app.Id, Name = "New", Description = "new description", IsActive = false });

        Sut.GetById(app.Id).Should().BeEquivalentTo(new Application
        {
            Id = app.Id, Name = "New", Description = "new description", IsActive = false
        });
    }

    [SkippableFact]
    public void Insert_WithNonAsciiText_RoundTripsExactly()
    {
        // Catches varchar vs nvarchar mistakes, which silently replace characters with '?'.
        const string name = "Café ☕ アプリ";

        InsertAndGet(name).Name.Should().Be(name);
    }

    [SkippableFact]
    public void Insert_WithMaximumLengthText_RoundTrips()
    {
        var name = new string('n', 70);
        var description = new string('d', 255);

        var app = InsertAndGet(name, description);

        app.Description.Should().Be(description);
    }
}
