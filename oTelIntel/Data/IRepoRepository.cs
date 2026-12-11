using oTelIntel.Models;

namespace oTelIntel.Data;

public interface IRepoRepository
{
    Repo? GetById(int id);
    void SetLastAnalysedAt(int id, DateTime analysedAt);
    int Insert(Repo repo);
    void Update(Repo repo);
    IEnumerable<Repo> GetAll();
    IReadOnlyList<Repo> GetRecentlyAnalysed(int limit);
    void Delete(int id);
}
