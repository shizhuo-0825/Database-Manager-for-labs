using DXApplication2.Common.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DXApplication2.Common.Data
{
    public static class CollectionService
    {
        public static async Task<int> CreateFromGroupsAsync(string? name, IEnumerable<int> groupIds)
        {
            var ids = groupIds.Distinct().ToList();
            using var db = new AppDbContext();

            if (string.IsNullOrWhiteSpace(name))
            {
                var mats = await db.DataGroups.Where(g => ids.Contains(g.Id))
                    .Select(g => g.Material).Distinct().ToListAsync();
                name = mats.Count > 0 ? string.Join(" + ", mats.Take(3)) : "Collection";
            }

            var col = new Collection { Name = name, Description = "", DefaultPlotTemplate = "" };
            db.Collections.Add(col);
            await db.SaveChangesAsync();

            foreach (var gid in ids)
                db.CollectionMembers.Add(new CollectionMember { CollectionId = col.Id, DataGroupId = gid });
            await db.SaveChangesAsync();
            return col.Id;
        }

        public static async Task DeleteAsync(int collectionId)
        {
            using var db = new AppDbContext();
            var members = await db.CollectionMembers.Where(m => m.CollectionId == collectionId).ToListAsync();
            db.CollectionMembers.RemoveRange(members);
            var col = await db.Collections.FindAsync(collectionId);
            if (col != null) db.Collections.Remove(col);
            await db.SaveChangesAsync();
        }

        public static async Task RenameAsync(int collectionId, string name, string description)
        {
            using var db = new AppDbContext();
            var col = await db.Collections.FindAsync(collectionId);
            if (col == null) return;
            col.Name = name; col.Description = description;
            await db.SaveChangesAsync();
        }

        public static async Task<List<DataRecord>> GetRecordsAsync(int collectionId)
        {
            using var db = new AppDbContext();
            var gids = await db.CollectionMembers.Where(m => m.CollectionId == collectionId)
                .Select(m => m.DataGroupId).ToListAsync();
            var q = db.DataRecords.Where(r => gids.Contains(r.DataGroupId) && !r.IsDeleted);
            if (!UiPreferences.ShowHidden) q = q.Where(r => !r.IsHidden);
            return await q.ToListAsync();
        }

        /// <summary>并集标签:覆盖所有成员组用到的类型。</summary>
        public static (string source, string method, string pump) UnionLabels(IEnumerable<DataGroup> groups)
        {
            var byCat = new Dictionary<string, SortedSet<string>>();
            foreach (var g in groups)
                foreach (var get in g.GroupExperimentTypes)
                {
                    var t = get.ExperimentType; if (t == null) continue;
                    var cat = t.Category ?? "None";
                    if (!byCat.TryGetValue(cat, out var s)) { s = new(System.StringComparer.OrdinalIgnoreCase); byCat[cat] = s; }
                    s.Add(t.Name);
                }
            string J(string c) => byCat.TryGetValue(c, out var s) ? string.Join(", ", s) : "";
            return (J("Source"), J("Method"), J("Pump"));
        }
        public static async Task<Collection?> GetAsync(int collectionId)
        {
            using var db = new AppDbContext();
            return await db.Collections
                .Include(c => c.CollectionMember)
                    .ThenInclude(m => m.DataGroup)
                        .ThenInclude(g => g.GroupExperimentTypes)
                            .ThenInclude(get => get.ExperimentType)
                .FirstOrDefaultAsync(c => c.Id == collectionId);
        }
    }
}