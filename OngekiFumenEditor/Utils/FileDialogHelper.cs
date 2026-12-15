using Caliburn.Micro;
using OngekiFumenEditor.Kernel.Audio;
using OngekiFumenEditor.Parser;
using OngekiFumenEditor.Properties;
using System.Collections.Generic;
using System.Linq;

namespace OngekiFumenEditor.Utils
{
    public static class FileDialogHelper
    {
        // (".nagekiProj","Nageki谱面文件")[]
        public static string BuildExtensionFilter(IEnumerable<(string ext, string desc)> extParams) => string.Join("|", extParams.Select(x => $"{x.desc} ({x.ext})|*{x.ext}"));
        public static string BuildExtensionFilter(params (string ext, string desc)[] extParams) => BuildExtensionFilter(extParams.AsEnumerable());

        private static string BuildExtensionFilterAndAll(IEnumerable<(string ext, string desc)> extParams)
            => $"{Resources.AllSupportFileFormat} *.*|{string.Join(";", extParams.Select(x => $"*{x.ext}"))}|" + BuildExtensionFilter(extParams);

        public static string GetSupportFumenFileExtensionFilter()
            => BuildExtensionFilter(IoC.Get<IFumenParserManager>().GetSerializerDescriptions().SelectMany(x => x.fileFormat.Select(y => (y, x.desc))));
        public static string GetSupportAudioFileExtensionFilter()
            => BuildExtensionFilter(IoC.Get<IAudioManager>().SupportAudioFileExtensionList);

        public static IEnumerable<(string ext, string desc)> GetSupportFumenFileExtensionFilterList()
            => IoC.Get<IFumenParserManager>().GetSerializerDescriptions().SelectMany(x => x.fileFormat.Select(y => (y, x.desc)));
        public static IEnumerable<(string ext, string desc)> GetSupportAudioFileExtensionFilterList()
            => IoC.Get<IAudioManager>().SupportAudioFileExtensionList;

        public static string OpenFile(string title, IEnumerable<(string ext, string desc)> extParams)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog();
            dialog.Title = title;
            dialog.Filter = BuildExtensionFilterAndAll(extParams);
            dialog.Multiselect = false;
            dialog.FilterIndex = 1;
            dialog.CheckFileExists = true;

            if (dialog.ShowDialog() == true)
                return dialog.FileName;
            return default;
        }

        public static string SaveFile(string title, IEnumerable<(string ext, string desc)> extParams)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog();
            dialog.Title = title;
            dialog.Filter = BuildExtensionFilterAndAll(extParams);

            if (dialog.ShowDialog() == true)
                return dialog.FileName;
            return default;
        }

        #region For Directory

        public static bool OpenDirectory(string title, out string folderPath, string initialDirectory = null)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (!string.IsNullOrWhiteSpace(title))
                dialog.Title = title;
            if (!string.IsNullOrWhiteSpace(initialDirectory))
                dialog.InitialDirectory = initialDirectory;

            if (dialog.ShowDialog() == true)
            {
                folderPath = dialog.FolderName;
                return true;
            }

            folderPath = null;
            return false;
        }

        #endregion
    }
}
