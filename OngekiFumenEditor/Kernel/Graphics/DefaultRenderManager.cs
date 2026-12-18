using Caliburn.Micro;
using OngekiFumenEditor.Utils;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace OngekiFumenEditor.Kernel.Graphics
{
    [Export(typeof(IRenderManager))]
    [PartCreationPolicy(CreationPolicy.Shared)]
    internal class DefaultRenderManager : IRenderManager
    {
        private IEnumerable<IRenderManagerImpl> implments;
        private IRenderManagerImpl currentImpl;

        public DefaultRenderManager()
        {
            implments = IoC.GetAll<IRenderManagerImpl>();
            if (implments.GroupBy(x => x.Name).FirstOrDefault(x => x.Count() > 1)?.Key is string conflictName)
                throw new Exception($"There are more render manager objects with same name: {conflictName}");
        }

        public IEnumerable<string> GetAvaliableRenderManagerImplNames()
        {
            return implments.Where(x => x.IsAvailable).Select(x => x.Name);
        }

        public IRenderManagerImpl GetCurrentRenderManagerImpl()
        {
            if (currentImpl != null)
                return currentImpl;

            var defaultName = Properties.ProgramSetting.Default.DefaultRenderManagerImplementName;
            var preferred = implments.FirstOrDefault(x => x.Name.Equals(defaultName, StringComparison.InvariantCultureIgnoreCase));
            if (preferred is { IsAvailable: true })
                return currentImpl = preferred;

            var fallback = implments.FirstOrDefault(x => x.IsAvailable) ?? implments.FirstOrDefault();
            if (fallback is not null && preferred is not null && !preferred.IsAvailable)
                Log.LogWarn($"Render manager '{preferred.Name}' is not available on this runtime; falling back to '{fallback.Name}'.");
            else if (fallback is not null && preferred is null && !string.IsNullOrWhiteSpace(defaultName))
                Log.LogWarn($"Render manager '{defaultName.Trim()}' was not found; falling back to '{fallback.Name}'.");
            return currentImpl = fallback;
        }

        public void SetRenderManagerImpl(string implName)
        {
            Properties.ProgramSetting.Default.DefaultRenderManagerImplementName = implName;
            Properties.ProgramSetting.Default.Save();
        }
    }
}
