using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using GTweak.Assets.UserControls;
using GTweak.Core.Interfaces;
using GTweak.Core.Model;
using GTweak.Modules.Common;
using GTweak.Modules.Extensions;
using GTweak.Modules.Managers;
using GTweak.Modules.Tweaks;

namespace GTweak.View
{
    public partial class SystemView : UserControl, IViewMarker
    {
        private readonly SystemTweaks _sysTweaks = new SystemTweaks();

        public SystemView()
        {
            InitializeComponent();
        }

        private void Tweak_MouseEnter(object sender, MouseEventArgs e) => DescBlock.ContentSource = sender;
        private void Tweak_MouseLeave(object sender, MouseEventArgs e) => DescBlock.ContentSource = null;

        private void Slider_SourceUpdated(object sender, DataTransferEventArgs e)
        {
            // SourceUpdated can run before Slider.Value exposes the new value.
            if (sender is Slider slider && e.TargetObject == slider && e.Property == Slider.ValueProperty &&
                slider.GetBindingExpression(Slider.ValueProperty)?.ResolvedSource is SystemModel setting)
            {
                uint value = (uint)setting.Value;
                JsonConfigManager.Write(JsonConfigManager.Section.System, setting.Name, value);
                _sysTweaks.Apply(setting.Name, value);
            }
        }

        private void TglButton_ChangedState(object sender, RoutedEventArgs e)
        {
            ToggleButton tglButton = (ToggleButton)sender;

            JsonConfigManager.Write(JsonConfigManager.Section.System, tglButton.Name, tglButton.State);

            DescBlock.ContentSource = tglButton;

            _sysTweaks.Apply(tglButton.Name, tglButton.State);

            PostActionAttribute postAction = tglButton.Name.GetPostAction(typeof(SystemTweaks.Toggle));

            if (postAction.HasAlert())
            {
                NotificationManager.Default().WithDelay(300).Perform(postAction.Alert);
            }
        }
    }
}
