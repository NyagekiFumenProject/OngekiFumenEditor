using AssocSupport;
using AssocSupport.Models;
using Caliburn.Micro;
using Gemini.Modules.Settings;
using OngekiFumenEditor.Kernel.Graphics;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Kernel.Graphics.Text;
using OngekiFumenEditor.Kernel.ProgramUpdater;
using OngekiFumenEditor.Kernel.ProgramUpdater.Dialogs.ViewModels;
using OngekiFumenEditor.Properties;
using OngekiFumenEditor.Utils;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace OngekiFumenEditor.Kernel.SettingPages.Program.ViewModels
{
    [Export(typeof(ISettingsEditor))]
    [PartCreationPolicy(CreationPolicy.Shared)]
    public class ProgramSettingViewModel : PropertyChangedBase, ISettingsEditor
    {
        public ProgramSetting Setting => ProgramSetting.Default;

        public bool EnableAssociate => !AssociationUtility.IsRegistered("OngekiFumenEditor", "NyagekiFumenProject");

        public IEnumerable<string> AvaliableRenderManagerImplNames => IoC.Get<IRenderManager>().GetAvaliableRenderManagerImplNames();

        /// <summary>编辑器字体家族候选：首项为空字符串表示使用平台默认字体。</summary>
        public IEnumerable<string> EditorFontFamilyNames { get; } = GetEditorFontFamilyNames();

        /// <summary>进程优先级档位候选，Value 与 <see cref="ProgramSetting.ProcessPriorityTier"/> 取值对应。</summary>
        public IEnumerable<KeyValuePair<int, string>> ProcessPriorityTierOptions { get; } = new[]
        {
            new KeyValuePair<int, string>(0, "Normal"),
            new KeyValuePair<int, string>(1, "BelowNormal"),
            new KeyValuePair<int, string>(2, "AboveNormal"),
            new KeyValuePair<int, string>(3, "High"),
        };

        private static IEnumerable<string> GetEditorFontFamilyNames()
        {
            var names = new List<string> { string.Empty };

            try
            {
                names.AddRange(SystemFontFamilyProvider.GetFamilyNames());
            }
            catch (Exception ex)
            {
                Log.LogWarn($"Failed to enumerate system font families: {ex.Message}");
            }

            var current = ProgramSetting.Default.EditorFontFamilyName;
            if (!string.IsNullOrWhiteSpace(current) && !names.Contains(current, StringComparer.OrdinalIgnoreCase))
                names.Add(current);

            return names
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Length == 0 ? 0 : 1)
                .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private bool enableAssociateNyagekiProj = true;
        public bool EnableAssociateNyagekiProj
        {
            get => enableAssociateNyagekiProj;
            set => Set(ref enableAssociateNyagekiProj, value);
        }

        private bool enableAssociateNyageki = true;
        public bool EnableAssociateNyageki
        {
            get => enableAssociateNyageki;
            set => Set(ref enableAssociateNyageki, value);
        }

        private bool enableAssociateOgkr = true;
        public bool EnableAssociateOgkr
        {
            get => enableAssociateOgkr;
            set => Set(ref enableAssociateOgkr, value);
        }

        private bool enableAssociateNyagekiScript = true;
        public bool EnableAssociateNyagekiScript
        {
            get => enableAssociateNyagekiScript;
            set => Set(ref enableAssociateNyagekiScript, value);
        }

        public ProgramSettingViewModel()
        {
            ProgramUpdater = IoC.Get<IProgramUpdater>();
            NormalizeRenderSelection();
            Setting.PropertyChanged += SettingPropertyChanged;
        }

        private void NormalizeRenderSelection()
        {
            var renderManagers = IoC.Get<IRenderManager>().GetAvaliableRenderManagerImplNames().ToArray();
            if (renderManagers.Length > 0 && !renderManagers.Contains(Setting.DefaultRenderManagerImplementName, StringComparer.OrdinalIgnoreCase))
                Setting.DefaultRenderManagerImplementName = renderManagers[0];
        }

        private void SettingPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Log.LogDebug($"logs setting property changed : {e.PropertyName}");
        }

        public string SettingsPageName => Resources.TabProgram;

        public string SettingsPagePath => Resources.TabEnviorment;

        public IProgramUpdater ProgramUpdater { get; }

        public void ApplyChanges()
        {
            Setting.Save();
        }

        public void OnDumpFolderPathButtonClick()
        {
            var initialDirectory = Path.GetFullPath(AppDirectoryHelper.ResolveRelative(Setting.DumpFileDirPath));
            if (FileDialogHelper.OpenDirectory(Resources.CrashDumpFileOutput, out var folderPath, initialDirectory))
            {
                if (!Directory.Exists(folderPath))
                {
                    MessageBox.Show(Resources.ErrorFolderIsEmpty);
                    OnDumpFolderPathButtonClick();
                    return;
                }
                Setting.DumpFileDirPath = folderPath;
                ApplyChanges();
            }
        }

        public void ThrowException()
        {
            Task.Run(() => throw new Exception("塔塔开!"));
        }

        public async void RegisterNyagekiAssociations()
        {
            var iconFolder = Path.Combine(AppDirectoryHelper.ExecutableDirectory, "Resources", "FileAssociationIcons");
            var iconFilePath = Path.Combine(iconFolder, "icon.ico");

            if (!File.Exists(iconFilePath))
            {
                Directory.CreateDirectory(iconFolder);
                var streamInfo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/OngekiFumenEditor;component/Resources/Icons/logo32.ico"));
                using var fs = streamInfo.Stream;
                using var fs2 = File.OpenWrite(iconFilePath);
                await fs.CopyToAsync(fs2);
            }

            var software = new Software
            {
                Name = "OngekiFumenEditor",
                CompanyName = "NyagekiFumenProject",
                Description = "Make Offgeki Great Again!",
                Icon = iconFilePath,
            };

            if (EnableAssociateNyagekiProj)
            {
                software.Identifiers.Add(new ProgrammaticID
                {
                    Type = new FileType
                    {
                        Extension = ".nyagekiProj",
                        ContentType = "application/sample",
                        PerceivedType = PerceivedTypes.Application,
                    },
                    Command = new ShellCommand
                    {
                        Path = Environment.ProcessPath,
                        Argument = "%1"
                    },
                    Description = "Ongeki Fumen Editor Fumen Project File",
                    Icon = iconFilePath,
                });
            }

            if (EnableAssociateNyageki)
            {
                software.Identifiers.Add(new ProgrammaticID
                {
                    Type = new FileType
                    {
                        Extension = ".nyageki",
                        ContentType = "application/sample",
                        PerceivedType = PerceivedTypes.Application,
                    },
                    Command = new ShellCommand
                    {
                        Path = Environment.ProcessPath,
                        Argument = "%1"
                    },
                    Description = "Ongeki Fumen Editor Fumen File",
                    Icon = iconFilePath,
                });
            }

            if (EnableAssociateOgkr)
            {
                software.Identifiers.Add(new ProgrammaticID
                {
                    Type = new FileType
                    {
                        Extension = ".ogkr",
                        ContentType = "application/sample",
                        PerceivedType = PerceivedTypes.Application,
                    },
                    Command = new ShellCommand
                    {
                        Path = Environment.ProcessPath,
                        Argument = "%1"
                    },
                    Description = "Ongeki Fumen File",
                    Icon = iconFilePath,
                });
            }

            if (EnableAssociateNyagekiScript)
            {
                software.Identifiers.Add(new ProgrammaticID
                {
                    Type = new FileType
                    {
                        Extension = ".nyagekiScript",
                        ContentType = "application/sample",
                        PerceivedType = PerceivedTypes.Application,
                    },
                    Command = new ShellCommand
                    {
                        Path = Environment.ProcessPath,
                        Argument = "%1"
                    },
                    Description = "Ongeki Fumen Editor Script File",
                    Icon = iconFilePath,
                });
            }

            if (software.Identifiers.Count == 0)
            {
                MessageBox.Show(Resources.RegisterOneFileTypeAtLeast, Resources.FileAssociation);
                return;
            }

            try
            {
                var content = JsonSerializer.Serialize(software);
                Log.LogDebug($"software = {content}");

                if (AssociationUtility.Register(software))
                    MessageBox.Show(Resources.RegisterSuccess, Resources.FileAssociation);
                else
                    MessageBox.Show(Resources.RegisterFail, Resources.FileAssociation);
            }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show(Resources.RequestAdminPermission, Resources.FileAssociation);
            }

            NotifyOfPropertyChange(() => EnableAssociate);
        }

        public void ResetAllSettings()
        {
            if (MessageBox.Show(Resources.ResetAllSettingComfirm, Resources.Warning, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;

            var settingList = new ApplicationSettingsBase[] {
                Properties.AudioPlayerToolViewerSetting.Default,
                Properties.AudioSetting.Default,
                Properties.EditorGlobalSetting.Default,
                Properties.LogSetting.Default,
                Properties.OptionGeneratorToolsSetting.Default,
                Properties.ProgramSetting.Default,
            };

            foreach (var setting in settingList)
            {
                setting.Reset();
                setting.Save();
            }

            MessageBox.Show(Resources.ResetCompleted);
        }

        public async Task CheckUpdate(ActionExecutionContext e)
        {
            using var _ = e.DisableSourceByDisposable();
            await ProgramUpdater.CheckUpdatable();
        }

        public async Task OpenShowNewVersionDialog(ActionExecutionContext e)
        {
            await IoC.Get<IWindowManager>().ShowWindowAsync(new ShowNewVersionDialogViewModel());
        }

        public async Task OpenRenderPerfomenceMeasurePanel()
        {
            await IoC.Get<IWindowManager>().ShowWindowAsync(IoC.Get<IRenderPerfomenceMeasurePanel>());
        }

        public void UnRegisterNyagekiAssociations()
        {
            try
            {
                if (AssociationUtility.Unregister("OngekiFumenEditor", "NyagekiFumenProject"))
                    MessageBox.Show(Resources.UnregisterSuccess, Resources.FileAssociation);
                else
                    MessageBox.Show(Resources.UnregisterFail, Resources.FileAssociation);
            }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show(Resources.RequestAdminPermission, Resources.FileAssociation);
            }
            catch
            {
                MessageBox.Show(Resources.UnregisterFail, Resources.FileAssociation);
            }

            NotifyOfPropertyChange(() => EnableAssociate);
        }
    }
}
