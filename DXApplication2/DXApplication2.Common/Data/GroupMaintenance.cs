using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DXApplication2.Common.Data
{
    /// <summary>彻底删除 Group 及其所有关联数据(records / analyses / types / collection members)。</summary>
    public static class GroupMaintenance
    {
        public static async Task HardDeleteGroupsAsync(IEnumerable<int> groupIds)
        {
            var ids = groupIds.Distinct().ToList();
            if (ids.Count == 0) return;

            using var db = new AppDbContext();
            await using var tx = await db.Database.BeginTransactionAsync();
            try
            {
                var recordIds = await db.DataRecords
                    .Where(r => ids.Contains(r.DataGroupId))
                    .Select(r => r.Id).ToListAsync();

                var analyses = await db.AnalysisParamss
                    .Where(a => recordIds.Contains(a.DataRecordId)).ToListAsync();
                db.AnalysisParamss.RemoveRange(analyses);

                // CollectionMembers 容错:表缺失时忽略,不让删除整体崩掉
                try
                {
                    var members = await db.CollectionMembers
                        .Where(m => ids.Contains(m.DataGroupId)).ToListAsync();
                    db.CollectionMembers.RemoveRange(members);
                }
                catch (Microsoft.Data.Sqlite.SqliteException) { }

                var types = await db.GroupExperimentTypes
                    .Where(t => ids.Contains(t.DataGroupId)).ToListAsync();
                db.GroupExperimentTypes.RemoveRange(types);

                var records = await db.DataRecords
                    .Where(r => ids.Contains(r.DataGroupId)).ToListAsync();
                db.DataRecords.RemoveRange(records);

                var groups = await db.DataGroups
                    .Where(g => ids.Contains(g.Id)).ToListAsync();
                db.DataGroups.RemoveRange(groups);

                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch
            {
                await tx.RollbackAsync();
                throw;
            }
        }
    }
}