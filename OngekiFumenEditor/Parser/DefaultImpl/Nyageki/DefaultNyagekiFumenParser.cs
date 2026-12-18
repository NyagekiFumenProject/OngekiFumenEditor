using OngekiFumenEditor.Base;
using OngekiFumenEditor.Utils;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace OngekiFumenEditor.Parser.DefaultImpl.Nyageki
{
    [Export(typeof(IFumenDeserializable))]
    public class DefaultNyagekiFumenParser : IFumenDeserializable
    {
        public const string FormatName = "Nyageki Fumen File";
        public string FileFormatName => FormatName;

        public static readonly string[] FumenFileExtensions = new[] { ".nyageki" };
        public string[] SupportFumenFileExtensions => FumenFileExtensions;

        Dictionary<string, INyagekiCommandParser> commandParsers;

        [ImportingConstructor]
        public DefaultNyagekiFumenParser([ImportMany] IEnumerable<INyagekiCommandParser> commandParsers)
        {
            this.commandParsers = new Dictionary<string, INyagekiCommandParser>(StringComparer.OrdinalIgnoreCase);
            foreach (var parser in commandParsers)
                this.commandParsers[parser.CommandName.Trim()] = parser;
        }

        public async Task<OngekiFumen> DeserializeAsync(Stream stream, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Offload buffered line reading and model construction onto the thread pool (matching DefaultOngekiFumenParser)
            // so synchronous StreamReader hits never stall the UI Dispatcher thread.
            return await Task.Run(() =>
            {
                using var reader = new StreamReader(stream);
                var fumen = new OngekiFumen();

                using var suppressionScope = CommonPropertyChangedBase.SuppressUIThreadMarshaling();
                var lineCount = 0;
                string line;
                while ((line = reader.ReadLine()) is not null)
                {
                    if ((++lineCount & 0xFF) == 0)
                        cancellationToken.ThrowIfCancellationRequested();

                    var seg = line.Split(':', 2);
                    var commandName = seg[0].Trim();

                    if (commandParsers.TryGetValue(commandName, out var commandParser))
                        commandParser.ParseAndApply(fumen, seg);
                }

                cancellationToken.ThrowIfCancellationRequested();

                fumen.Setup();
                return fumen;
            }, cancellationToken);
        }
    }
}
