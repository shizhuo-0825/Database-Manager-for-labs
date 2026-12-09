using System.Windows;
using DXApplication2.Common.Agent;

namespace DXApplication2.Modules.Views
{
    public partial class AgentSettingsWindow : Window
    {
        public AgentSettingsWindow()
        {
            InitializeComponent();
            var c = AgentSettingsStore.Load();
            KeyBox.Text = c.ApiKey; ModelBox.Text = c.Model; UrlBox.Text = c.BaseUrl;
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            AgentSettingsStore.Save(new AgentConfig
            {
                ApiKey = KeyBox.Text.Trim(),
                Model = ModelBox.Text.Trim(),
                BaseUrl = UrlBox.Text.Trim()
            });
            DialogResult = true;
        }
        
    }
}