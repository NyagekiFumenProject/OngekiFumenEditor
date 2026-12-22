using Caliburn.Micro;
using Gemini.Framework;
using Gemini.Framework.Services;
using OngekiFumenEditor.Base;
using OngekiFumenEditor.Kernel.Audio;
using OngekiFumenEditor.Kernel.RecentFiles;
using OngekiFumenEditor.Modules.FumenVisualEditor;
using OngekiFumenEditor.Modules.FumenVisualEditor.Base;
using OngekiFumenEditor.Modules.FumenVisualEditor.Models;
using OngekiFumenEditor.Modules.OgkiFumenListBrowser.Models;
using OngekiFumenEditor.Parser;
using OngekiFumenEditor.Properties;
using OngekiFumenEditor.Utils;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Xml.Linq;
using System.Xml.XPath;

namespace OngekiFumenEditor.Modules.OgkiFumenListBrowser.ViewModels
{
    [Export(typeof(IOgkiFumenListBrowser))]
    public sealed class OgkiFumenListBrowserViewModel : WindowBase, IOgkiFumenListBrowser
    {
        private List<OngekiFumenSet> fumenSets = new();

        public string RootFolderPath
        {
            get;
            set
            {
                Set(ref field, value);
                RefreshList();
            }
        }

        public bool IsBusy
        {
            get;
            set => Set(ref field, value);
        }

        public string Keywords
        {
            get;
            set => Set(ref field, value);
        }

        public string BpmMin
        {
            get;
            set => Set(ref field, value);
        }

        public string BpmMax
        {
            get;
            set => Set(ref field, value);
        }

        public ObservableCollection<OngekiFumenSet> DisplayFumenSets { get; } = new ObservableCollection<OngekiFumenSet>();

        public OgkiFumenListBrowserViewModel()
        {
            DisplayName = Resources.OgkiFumenListBrowser;
            RootFolderPath = OptionGeneratorToolsSetting.Default.LastLoadedGameFolder;
        }

        protected override void OnViewLoaded(object view)
        {
            base.OnViewLoaded(view);
            if (Directory.Exists(RootFolderPath))
                RefreshList();
        }

        private async void RefreshList()
        {
            fumenSets.Clear();
            DisplayFumenSets.Clear();

            if (!Directory.Exists(RootFolderPath))
                return;

            IsBusy = true;

            var folder = await SearchFumenSet(RootFolderPath);

            fumenSets.AddRange(folder);
            IsBusy = false;

            ApplyKeywords();
        }

        public void ApplyKeywords()
        {
            var keyword = Keywords?.ToLowerInvariant();

            static int LevenshteinDistance(string s1, string s2)
            {
                if (s1.Contains(s2, StringComparison.InvariantCultureIgnoreCase) || s2.Contains(s1, StringComparison.InvariantCultureIgnoreCase))
                    return 0;

                int[,] dp = new int[s1.Length + 1, s2.Length + 1];

                for (int i = 0; i <= s1.Length; i++)
                {
                    dp[i, 0] = i;
                }

                for (int j = 0; j <= s2.Length; j++)
                {
                    dp[0, j] = j;
                }

                for (int i = 1; i <= s1.Length; i++)
                {
                    for (int j = 1; j <= s2.Length; j++)
                    {
                        int cost = (s1[i - 1] == s2[j - 1]) ? 0 : 1;
                        dp[i, j] = Math.Min(Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1), dp[i - 1, j - 1] + cost);
                    }
                }

                return dp[s1.Length, s2.Length];
            }

            int fuzzyCalc(IEnumerable<string> strs)
            {
                var goodVal = int.MaxValue;

                foreach (var str in strs.FilterNull())
                {
                    var modCount = LevenshteinDistance(str.ToLowerInvariant(), keyword);
                    goodVal = Math.Min(modCount, goodVal);
                }

                return goodVal;
            }

            DisplayFumenSets.Clear();

            var result = string.IsNullOrWhiteSpace(keyword) ? fumenSets : fumenSets.Select(r =>
            {
                var provideStrings = new[]
                {
                    r.Artist,
                    r.Title,
                }.Concat(r.Difficults.Select(x => x.Creator));

                var q = fuzzyCalc(provideStrings);

                return (q, r);
            }).Where(x => x.q < 5).OrderBy(x => x.q).Select(x => x.r);

            float? minBpm = float.TryParse(BpmMin, out var minVal) ? minVal : null;
            float? maxBpm = float.TryParse(BpmMax, out var maxVal) ? maxVal : null;

            if (minBpm.HasValue || maxBpm.HasValue)
            {
                result = result.Where(set => set.Difficults.Any(d =>
                    (!minBpm.HasValue || d.Bpm >= minBpm.Value) &&
                    (!maxBpm.HasValue || d.Bpm <= maxBpm.Value)));
            }

            DisplayFumenSets.AddRange(result);
        }

        public void SelectFolder()
        {
            if (!FileDialogHelper.OpenDirectory(Resources.SelectGameRootFolder, out var folderPath))
                return;

            RootFolderPath = folderPath;
            Properties.OptionGeneratorToolsSetting.Default.LastLoadedGameFolder = RootFolderPath;
            Properties.OptionGeneratorToolsSetting.Default.Save();
        }

        public async Task<Folder> BuildFolder(string folderPath, Dictionary<string, string> resourceMap)
        {
            var folder = new Folder();
            folder.Name = Path.GetFileName(folderPath);

            var subFolderPaths = Directory.GetDirectories(folderPath);

            await Task.WhenAll(subFolderPaths.Select(subFolderPath => Task.Run(async () =>
            {
                var subFolder = await BuildFolder(subFolderPath, resourceMap);
                if (!subFolder.IsEmpty)
                    folder.SubFolders.Add(subFolder);
            })).ToArray());

            var folderName = Path.GetFileName(folderPath).ToLowerInvariant();

            if (folderName == "music")
            {
                var musicFilePaths = Directory.GetFiles(folderPath, "Music.xml", SearchOption.AllDirectories);
                foreach (var musicFilePath in musicFilePaths)
                {
                    if ((await BuildFumenSet(musicFilePath)) is OngekiFumenSet set)
                        folder.FumenSets.Add(set);
                }
            }
            else if (folderName == "musicsource")
            {
                var musicSourceFilePaths = Directory.GetFiles(folderPath, "MusicSource.xml", SearchOption.AllDirectories);
                foreach (var musicSourceFilePath in musicSourceFilePaths)
                {
                    await BuildMusicSource(musicSourceFilePath, resourceMap);
                }
            }
            else if (folderName == "assets")
            {
                var files = Directory.GetFiles(folderPath, "ui_jacket_*_s");
                foreach (var file in files)
                    BuildAssets(file, resourceMap);
            }

            return folder;
        }

        private void BuildAssets(string file, Dictionary<string, string> resourceMap)
        {
            if (!int.TryParse(Path.GetFileName(file).Replace("ui_jacket_", string.Empty).Replace("_s", string.Empty), out var id))
                return;
            lock (resourceMap)
            {
                resourceMap["asset_" + id] = file;
            }
        }

        private async Task BuildMusicSource(string musicSourceFilePath, Dictionary<string, string> resourceMap)
        {
            using var fs = File.OpenRead(musicSourceFilePath);
            var musicXml = await XDocument.LoadAsync(fs, LoadOptions.None, default);

            string GetString(string name, string sub = "str")
            {
                var element = musicXml.XPathSelectElement($@"//{name}[1]/{sub}[1]");
                if (element?.Value is string strValue)
                    return strValue;
                return string.Empty;
            }

            if (!int.TryParse(GetString("Name", "id"), out var id))
                return;

            var acbFileName = GetString("acbFile", "path");
            var acbFilePath = Path.Combine(Path.GetDirectoryName(musicSourceFilePath), acbFileName);

            if (!File.Exists(acbFilePath))
                return;

            lock (resourceMap)
            {
                resourceMap["audio_" + id] = acbFilePath;
            }
        }

        private async Task<OngekiFumenSet> BuildFumenSet(string musicXmlFilePath)
        {
            if (!File.Exists(musicXmlFilePath))
                return null;

            using var fs = File.OpenRead(musicXmlFilePath);
            var musicXml = await XDocument.LoadAsync(fs, LoadOptions.None, default);

            string GetString(string name)
            {
                var element = musicXml.XPathSelectElement($@"//{name}[1]/str[1]");
                if (element?.Value is string strValue)
                    return strValue;
                return string.Empty;
            }

            int GetId(string name)
            {
                var element = musicXml.XPathSelectElement($@"//{name}[1]/id[1]");
                if (element?.Value is string strValue)
                    return int.Parse(strValue);
                return 0;
            }

            var set = new OngekiFumenSet(musicXmlFilePath, musicXml);

            return set.Difficults.Count > 0 ? set : default;
        }

        public async void LoadFumen(OngekiFumenDiff diff)
        {
            if (IsBusy || diff is null)
                return;

            IsBusy = true;
            var docName = $"[{Resources.FastOpen}] {diff.RefSet.Title}";
            using var session = await EditorLoadingSession.BeginAsync(EditorLoadingStep.Preparing, docName);
            try
            {
                if (string.IsNullOrWhiteSpace(diff.RefSet.AudioFilePath))
                {
                    MessageBox.Show(Resources.CantOpenByAudioFileNotFound.Format(diff.RefSet.Title));
                    return;
                }

                session.ReportStep(EditorLoadingStep.Parsing);
                var cancellationToken = session.CancellationToken;
                var fumenTask = DeserializeFumenFileAsync(diff.FilePath, cancellationToken);
                var durationTask = IoC.Get<IAudioManager>().GetAudioDurationAsync(diff.RefSet.AudioFilePath, cancellationToken);
                await Task.WhenAll(fumenTask, durationTask);

                var newProj = new EditorProjectDataModel();
                newProj.FumenFilePath = diff.FilePath;
                newProj.Fumen = await fumenTask;
                newProj.AudioFilePath = diff.RefSet.AudioFilePath;
                newProj.AudioDuration = await durationTask;

                var fumenProvider = IoC.Get<IFumenVisualEditorProvider>();
                var editor = IoC.Get<IFumenVisualEditorProvider>().Create();
                editor.DisplayName = docName;

                var viewAware = (IViewAware)editor;
                viewAware.ViewAttached += (sender, e) =>
                {
                    var frameworkElement = (FrameworkElement)e.View;

                    RoutedEventHandler loadedHandler = null;
                    loadedHandler = async (sender2, e2) =>
                    {
                        frameworkElement.Loaded -= loadedHandler;
                        await fumenProvider.Open(editor, newProj, session);

                        IoC.Get<IEditorRecentFilesManager>().PostRecord(new(diff.FilePath, docName, RecentOpenType.CommandOpen));
                    };
                    frameworkElement.Loaded += loadedHandler;
                };

                await IoC.Get<IShell>().OpenDocumentAsync(editor);
                await session.Completion;
            }
            catch
            {
                // 取消时 session 已由对话框侧记为 Cancelled，这里的 Complete 只是兜底异常路径，避免对话框滞留。
                session.Complete(EditorLoadingOutcome.Failed);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private static async Task<OngekiFumen> DeserializeFumenFileAsync(string fumenFilePath, CancellationToken cancellationToken)
        {
            using var fs = File.OpenRead(fumenFilePath);
            return await IoC.Get<IFumenParserManager>().GetDeserializer(fumenFilePath).DeserializeAsync(fs, cancellationToken);
        }

        public async Task<IEnumerable<OngekiFumenSet>> SearchFumenSet(string searchFolder)
        {
            var resourceMap = new Dictionary<string, string>();
            var sets = new List<OngekiFumenSet>();
            var folder = await BuildFolder(searchFolder, resourceMap);

            IEnumerable<OngekiFumenSet> GetSet(Folder folder) =>
                folder.FumenSets.Concat(folder.SubFolders.SelectMany(x => GetSet(x)));

            Parallel.ForEach(GetSet(folder), s =>
            {
                s.JacketFilePath = resourceMap.TryGetValue("asset_" + s.MusicId, out var j) ? j : s.JacketFilePath;
                s.AudioFilePath = resourceMap.TryGetValue("audio_" + s.MusicSourceId, out var a) ? a : s.AudioFilePath;
            });

            sets.AddRange(GetSet(folder).OrderBy(x => x.MusicId).DistinctContinuousBy(x => x.MusicId));

            return sets;
        }
    }
}
