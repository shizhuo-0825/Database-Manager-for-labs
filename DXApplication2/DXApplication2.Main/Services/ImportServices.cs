using Microsoft.EntityFrameworkCore;
using System.Linq;
using DXApplication2.Common.Data;
using System.Threading.Tasks;
using System;
using static DevExpress.Utils.Svg.CommonSvgImages;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using DXApplication2.Common.Models;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Diagnostics;
using System.Globalization;

namespace DXApplication2.Main.Services
{
    public class ImportService
    {


        public async Task FullRebuildImportAsync()
        {
            using var db = new AppDbContext();

            // 所有已登记文件夹，而不是只取最近一个
            var folderPaths = await db.DataFolders
                .Select(f => f.FolderPath)
                .Where(p => !string.IsNullOrEmpty(p))
                .ToListAsync();

            if (folderPaths.Count == 0)
                return;

            await using var transaction = await db.Database.BeginTransactionAsync();

            try
            {
                // 找出“位于任一已登记文件夹子树下”的所有 Group（父/子重叠也只算一次）
                var allGroups = await db.DataGroups.ToListAsync();
                var groups = allGroups
                    .Where(g => folderPaths.Any(fp =>
                        g.CsvPath.StartsWith(fp, StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                if (groups.Count > 0)
                {
                    var groupIds = groups.Select(g => g.Id).ToList();

                    var records = await db.DataRecords
                        .Where(x => groupIds.Contains(x.DataGroupId))
                        .ToListAsync();
                    var recordIds = records.Select(r => r.Id).ToList();

                    // CollectionMember
                    var members = await db.CollectionMembers
                        .Where(x => groupIds.Contains(x.DataGroupId))
                        .ToListAsync();
                    db.CollectionMembers.RemoveRange(members);

                    // ExperimentType 关联
                    var types = await db.GroupExperimentTypes
                        .Where(x => groupIds.Contains(x.DataGroupId))
                        .ToListAsync();
                    db.GroupExperimentTypes.RemoveRange(types);

                    // Analysis
                    var analyses = await db.AnalysisParamss
                        .Where(a => recordIds.Contains(a.DataRecordId))
                        .ToListAsync();
                    db.AnalysisParamss.RemoveRange(analyses);

                    db.DataRecords.RemoveRange(records);
                    db.DataGroups.RemoveRange(groups);

                    await db.SaveChangesAsync();
                }

                await transaction.CommitAsync();

                // 清理完成后重新导入（IncrementalImportAsync 现在也会扫全部文件夹）
                await IncrementalImportAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
        public async Task DeleteAllDataAsync()
        {
            using var db = new AppDbContext();
            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                // 逆向依赖顺序删除

                // 1. CollectionMembers(关系表,引用 Collection 和 DataGroup)
                var members = await db.CollectionMembers.ToListAsync();
                db.CollectionMembers.RemoveRange(members);

                // 2. Collections
                var collections = await db.Collections.ToListAsync();
                db.Collections.RemoveRange(collections);

                // 3. GroupExperimentTypes(关系表,引用 DataGroup 和 ExperimentType)
                var groupTypes = await db.GroupExperimentTypes.ToListAsync();
                db.GroupExperimentTypes.RemoveRange(groupTypes);

                // 4. AnalysisParamss(引用 DataRecord)
                var analyses = await db.AnalysisParamss.ToListAsync();
                db.AnalysisParamss.RemoveRange(analyses);

                // 5. DataRecords(引用 DataGroup)
                var records = await db.DataRecords.ToListAsync();
                db.DataRecords.RemoveRange(records);

                // 6. DataGroups
                var groups = await db.DataGroups.ToListAsync();
                db.DataGroups.RemoveRange(groups);

                // 7. DataFolders(不被别的表引用)
                var folders = await db.DataFolders.ToListAsync();
                db.DataFolders.RemoveRange(folders);

                // 注意:不删 ExperimentTypes 和 ExperimentParams(用户配置)

                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
        private async Task<List<string>> FindDatabaseCsvFilesAsync(string folderPath)
        {
            return await Task.Run(() =>
            {
                return Directory
                    .EnumerateFiles(folderPath, "database.csv", SearchOption.AllDirectories)
                    .ToList();
            });
        }
        private async Task<string> CalculateCsvHashAsync(string csvPath)
        {
            await using var stream = new FileStream(
                csvPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);

            using var sha256 = SHA256.Create();

            var hashBytes = await sha256.ComputeHashAsync(stream);

            return Convert.ToHexString(hashBytes);
        }



        private async Task ImportCsvDataAsync(AppDbContext db, DataGroup group, string csvPath)
        {
            using var reader = new StreamReader(csvPath);

            var csvDirectory = Path.GetDirectoryName(csvPath)!;

            var ascFiles = Directory
                .EnumerateFiles(csvDirectory, "*.asc", SearchOption.TopDirectoryOnly)
                .ToList();

            // 读取第一行
            var headerLine = await reader.ReadLineAsync();

            if (string.IsNullOrWhiteSpace(headerLine))
                return;

            var headers = headerLine
                .Split(',')
                .Select(x => x.Trim())
                .ToArray();

            var existing = await db.ExperimentParamss
                .Select(x => x.FieldName)
                .ToListAsync();

            var timestampIndex = Array.FindIndex(
                headers,
                h => h.Equals("Timestamp", StringComparison.OrdinalIgnoreCase));

            if (timestampIndex < 0)
                return;

            foreach (var field in headers)
            {
                if (existing.Contains(field, StringComparer.OrdinalIgnoreCase))
                    continue;

                db.ExperimentParamss.Add(new ExperimentParams
                {
                    FieldName = field,
                    IsDeprecated = false,
                    FirstSeenAt = DateTime.Now
                });
            }

            // 1. 先把所有数据行读到内存
            var allLines = new List<string>();
            while (!reader.EndOfStream)
            {
                var line = await reader.ReadLineAsync();
                if (string.IsNullOrWhiteSpace(line)) continue;
                allLines.Add(line);
            }

            // 2. 计算补 0 宽度(至少 3 位,让小数据集也好看)
            int totalRows = allLines.Count;
            int width = Math.Max(3, totalRows.ToString().Length);

            // 3. 遍历生成 records
            for (int rowIndex = 0; rowIndex < allLines.Count; rowIndex++)
            {
                var line = allLines[rowIndex];
                var values = line.Split(',');

                var timestamp = values[timestampIndex];

                var parameters = new Dictionary<string, string>();

                for (int i = 0; i < headers.Length; i++)
                {
                    if (i == timestampIndex) continue;
                    if (i < values.Length)
                        parameters[headers[i]] = values[i];
                }

                string imagePath = string.Empty;

                for (int i = 0; i < ascFiles.Count; i++)
                {
                    if (Path.GetFileNameWithoutExtension(ascFiles[i])
                        .Contains(timestamp, StringComparison.OrdinalIgnoreCase))
                    {
                        imagePath = ascFiles[i];
                        ascFiles.RemoveAt(i);
                        break;
                    }
                }

                var record = new DataRecord
                {
                    DataGroup = group,
                    RecordName = timestamp,
                    RowIndex = rowIndex.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0'),
                    ImageFilePath = imagePath,
                    ExptParams = JsonSerializer.Serialize(parameters)
                };

                db.DataRecords.Add(record);
            }
        }

        public async Task IncrementalImportAsync()
        {
            using var db = new AppDbContext();

            // ① 扫“所有”已登记文件夹，而不是只取最近一个
            var folderPaths = await db.DataFolders
                .Select(f => f.FolderPath)
                .ToListAsync();

            if (folderPaths.Count == 0)
                return;

            var experimentTypes = await db.ExperimentTypes
                .AsNoTracking()
                .ToListAsync();

            // 汇总所有文件夹下的 database.csv；父/子都登记时去重
            var csvFiles = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var folderPath in folderPaths)
            {
                if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                    continue;

                foreach (var csv in await FindDatabaseCsvFilesAsync(folderPath))
                    if (seen.Add(csv))
                        csvFiles.Add(csv);
            }

            foreach (var csv in csvFiles)
            {
                var hash = await CalculateCsvHashAsync(csv);

                // ② 身份一律以 CsvPath 为准：同路径且 hash 没变 → 跳过
                var oldGroup = await db.DataGroups
                    .FirstOrDefaultAsync(x => x.CsvPath == csv);

                if (oldGroup != null && oldGroup.CsvHash == hash)
                    continue;
                if (oldGroup == null)
                {
                    var moved = (await db.DataGroups
                            .Where(g => g.CsvHash == hash)
                            .ToListAsync())
                        .FirstOrDefault(g =>
                            !string.IsNullOrEmpty(g.CsvPath) && !File.Exists(g.CsvPath));

                    if (moved != null)
                    {
                        moved.CsvPath = csv;
                        await db.SaveChangesAsync();
                        continue;
                    }
                }
                var directory = Path.GetDirectoryName(csv);
                if (directory == null) continue;

                var fields = directory
                    .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
                    .SelectMany(x => x.Split('_', StringSplitOptions.RemoveEmptyEntries))
                    .ToList();

                // 找日期（目录名里 yyyyMMdd）
                int dateIndex = -1;
                DateTime experimentDate = default;
                for (int i = fields.Count - 1; i >= 0; i--)
                {
                    if (Regex.IsMatch(fields[i], @"^\d{8}$") &&
                        DateTime.TryParseExact(fields[i], "yyyyMMdd", null,
                            System.Globalization.DateTimeStyles.None, out experimentDate))
                    {
                        dateIndex = i;
                        break;
                    }
                }
                if (dateIndex < 0) continue; // 没日期，不导入

                var matchedTypes = experimentTypes
                    .Where(t => fields.Any(f =>
                        string.Equals(f, t.Name, StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                var material = string.Join(" ",
                    fields.Skip(dateIndex + 1)
                          .Where(f => !matchedTypes.Any(t =>
                              string.Equals(f, t.Name, StringComparison.OrdinalIgnoreCase))));

                DataGroup group;
                if (oldGroup != null)
                {
                    // 同路径但 hash 变了：清掉旧 Records/Analyses/Types，复用实体重导
                    var oldRecords = await db.DataRecords
                        .Where(r => r.DataGroupId == oldGroup.Id).ToListAsync();
                    var oldRecordIds = oldRecords.Select(r => r.Id).ToList();

                    var oldAnalyses = await db.AnalysisParamss
                        .Where(a => oldRecordIds.Contains(a.DataRecordId)).ToListAsync();
                    db.AnalysisParamss.RemoveRange(oldAnalyses);
                    db.DataRecords.RemoveRange(oldRecords);

                    var oldTypes = await db.GroupExperimentTypes
                        .Where(t => t.DataGroupId == oldGroup.Id).ToListAsync();
                    db.GroupExperimentTypes.RemoveRange(oldTypes);

                    oldGroup.Material = material;
                    oldGroup.ExperimentDate = experimentDate;
                    oldGroup.CsvHash = hash;
                    group = oldGroup;
                }
                else
                {
                    group = new DataGroup
                    {
                        Material = material,
                        ExperimentDate = experimentDate,
                        CsvPath = csv,
                        CsvHash = hash
                    };
                    db.DataGroups.Add(group);
                }

                foreach (var type in matchedTypes)
                    group.GroupExperimentTypes.Add(
                        new GroupExperimentType { ExperimentTypeId = type.Id });

                if (!matchedTypes.Any())
                {
                    var noneType = experimentTypes.First(t => t.Name == "None");
                    group.GroupExperimentTypes.Add(
                        new GroupExperimentType { ExperimentTypeId = noneType.Id });
                }

                await ImportCsvDataAsync(db, group, csv);
            }

            await db.SaveChangesAsync();
        }
    }
}