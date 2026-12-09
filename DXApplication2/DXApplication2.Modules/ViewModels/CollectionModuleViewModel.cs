using DevExpress.Mvvm;
using DXApplication2.Common;
using DXApplication2.Common.Data;
using DXApplication2.Common.Messages;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using MessageBox = System.Windows.MessageBox;

namespace DXApplication2.Modules.ViewModels
{
    public class CollectionRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int MemberCount { get; set; }
        public string Source { get; set; } = "";
        public string Method { get; set; } = "";
        public string Pump { get; set; } = "";
    }

    public class CollectionModuleViewModel : ViewModelBase
    {
        public string Title => "Collection";
        private bool _isActive;
        public bool IsActive { get => _isActive; set { _isActive = value; RaisePropertyChanged(nameof(IsActive)); } }

        public ObservableCollection<CollectionRow> Rows { get; } = new();

        private CollectionRow? _selectedRow;
        public CollectionRow? SelectedRow
        {
            get => _selectedRow;
            set { _selectedRow = value; RaisePropertyChanged(nameof(SelectedRow)); _ = BroadcastAsync(); }
        }

        public DelegateCommand DeleteCommand { get; }
        public DelegateCommand SaveCommand { get; }
        public DelegateCommand ReloadCommand { get; }
        public DelegateCommand OpenRecordsCommand { get; }
        public CollectionModuleViewModel()
        {
            DeleteCommand = new DelegateCommand(async () => await DeleteAsync());
            SaveCommand = new DelegateCommand(async () => await SaveAsync());
            ReloadCommand = new DelegateCommand(async () => await LoadAsync());
            OpenRecordsCommand = new DelegateCommand(OpenRecords);
            Messenger.Default.Register<RefreshCollectionsMessage>(this, m => { _ = LoadAsync(); });
            _ = LoadAsync();
        }
        private void OpenRecords()
        {
            if (SelectedRow == null) return;
            Messenger.Default.Send(new OpenRecordsForCollectionMessage { CollectionId = SelectedRow.Id });
        }
        public async Task LoadAsync()
        {
            try
            {
                using var db = new AppDbContext();
                var cols = await db.Collections
                    .Include(c => c.CollectionMember)
                        .ThenInclude(m => m.DataGroup)
                            .ThenInclude(g => g.GroupExperimentTypes)
                                .ThenInclude(get => get.ExperimentType)
                    .ToListAsync();

                Rows.Clear();
                foreach (var c in cols)
                {
                    var groups = c.CollectionMember.Select(m => m.DataGroup).Where(g => g != null).ToList();
                    var (s, me, p) = CollectionService.UnionLabels(groups);
                    Rows.Add(new CollectionRow
                    {
                        Id = c.Id,
                        Name = c.Name ?? "",
                        Description = c.Description ?? "",
                        MemberCount = groups.Count,
                        Source = s,
                        Method = me,
                        Pump = p
                    });
                }
            }
            catch (Exception ex) { MessageBox.Show($"Load failed: {ex.Message}", "Collection"); }
        }

        private async Task BroadcastAsync()
        {
            if (SelectedRow == null) return;
            var records = await CollectionService.GetRecordsAsync(SelectedRow.Id);
            Messenger.Default.Send(new SelectedRecordsChangedMessage
            {
                Records = records,
                Source = "Collection"
            });
        }

        private async Task DeleteAsync()
        {
            if (SelectedRow == null) return;
            if (MessageBox.Show($"删除 Collection “{SelectedRow.Name}”?(不影响其中的 Group)",
                "Delete", System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes) return;
            await CollectionService.DeleteAsync(SelectedRow.Id);
            await LoadAsync();
        }

        private async Task SaveAsync()
        {
            if (SelectedRow == null) return;
            await CollectionService.RenameAsync(SelectedRow.Id, SelectedRow.Name, SelectedRow.Description);
        }
    }
}