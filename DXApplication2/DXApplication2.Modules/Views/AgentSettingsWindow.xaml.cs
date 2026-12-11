using System.Windows;
using DXApplication2.Common.Agent;

namespace DXApplication2.Modules.Views
{
    public partial class AgentSettingsWindow : Window
    {
        private static readonly string[] DepthEmoji = { "⚡", "🏃", "⚖", "🔍", "🧠" };

        public AgentSettingsWindow()
        {
            InitializeComponent();
            var c = AgentSettingsStore.Load();
            KeyBox.Text = c.ApiKey; ModelBox.Text = c.Model; UrlBox.Text = c.BaseUrl;
            DepthSlider.Value = c.DepthPreset;
            UpdateDepthUi(c.DepthPreset);          // 值没变不触发 ValueChanged,这里兜底
        }

        private void DepthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
            => UpdateDepthUi((int)DepthSlider.Value);

        private void UpdateDepthUi(int p)
        {
            if (p < 0 || p > 4) p = 2;
            if (DepthName != null) DepthName.Text = DepthEmoji[p] + " " + DepthPresets.Names[p];
            if (BgImage != null)
            {
                try
                {
                    BgImage.Source = new System.Windows.Media.Imaging.BitmapImage(
                        new System.Uri($"pack://application:,,,/DXApplication2.Modules;component/Images/depth{p}.png"));
                }
                catch { BgImage.Source = null; }   // 缺某张图不崩,退回无背景
            }
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            AgentSettingsStore.Save(new AgentConfig
            {
                ApiKey = KeyBox.Text.Trim(),
                Model = ModelBox.Text.Trim(),
                BaseUrl = UrlBox.Text.Trim(),
                DepthPreset = (int)DepthSlider.Value      // ← 存档位
            });
            DialogResult = true;
        }
    }
}