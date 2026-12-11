using oTelIntel.Models;

namespace oTelIntel.Data;

public interface IApplicationRepository
{
    IEnumerable<Application> GetAll();
    Application? GetById(int id);
    void Insert(Application app);
    void Update(Application app);
}
