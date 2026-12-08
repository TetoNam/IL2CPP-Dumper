using System;
using System.Collections.Generic;

namespace Il2CppDumper
{
    /// <summary>
    /// Questions the dump pipeline may need to ask a human. <c>null</c> means "no answer available".
    /// </summary>
    public interface IDumpPrompts
    {
        ulong? AskDumpAddress();
        (ulong CodeRegistration, ulong MetadataRegistration)? AskRegistrations();
        int? AskFatIndex(IReadOnlyList<string> choices);
    }

    /// <summary>
    /// Original console behavior. Answers may be piped through stdin; at end of input the questions
    /// return null instead of blocking (the dump address keeps the original 0 = "force continue").
    /// </summary>
    public sealed class ConsolePrompts : IDumpPrompts
    {
        public ulong? AskDumpAddress()
        {
            Console.WriteLine("Input il2cpp dump address or input 0 to force continue:");
            var line = Console.ReadLine();
            return line == null ? 0 : Convert.ToUInt64(line, 16);
        }

        public (ulong CodeRegistration, ulong MetadataRegistration)? AskRegistrations()
        {
            Console.Write("Input CodeRegistration: ");
            var code = Console.ReadLine();
            if (code == null)
            {
                return null;
            }
            Console.Write("Input MetadataRegistration: ");
            var meta = Console.ReadLine();
            if (meta == null)
            {
                return null;
            }
            return (Convert.ToUInt64(code, 16), Convert.ToUInt64(meta, 16));
        }

        public int? AskFatIndex(IReadOnlyList<string> choices)
        {
            Console.Write("Select Platform: ");
            for (var i = 0; i < choices.Count; i++)
            {
                Console.Write($"{i + 1}.{choices[i]} ");
            }
            Console.WriteLine();
            if (Console.IsInputRedirected)
            {
                var line = Console.ReadLine();
                return line == null ? null : int.Parse(line.Trim()) - 1;
            }
            var key = Console.ReadKey(true);
            return int.Parse(key.KeyChar.ToString()) - 1;
        }
    }
}
