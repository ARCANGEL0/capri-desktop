using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        // skydive v2: exact desktop asks ("muda meu idioma pra ingles", "open firefox on workspace 3") go straight to her hands.
        // no chat brain in between - a weak/flaky chat model kept answering "deck fought me" instead of starting the job
        private void SkyHeard(string text, ref Func<string, string> handed)
        {
            if (!ComputerJobs.Skydive() || !ComputerJobs.Supported || Hands.NativeWork == null || Saved.NoAi) return;
            SkyBook book = SkyBook.read(SkydiveDesk.Ask("handbook", 1 << 18, 4000) ?? "");
            if (SkyMoves.tryFast(text, book).Count == 0) return;
            handed = delegate(string line)
            {
                int turn = Volatile.Read(ref asking);
                string said = Hands.NativeWork(new ToolArguments { Task = line, Asked = line });
                Brain.Log("skydive", -1, "job ended: " + said);
                if (turn == Volatile.Read(ref asking)) Brain.Remember(line, said);
                return said;
            };
        }

        // bridge kind "job": scripts/keybinds hand her a desktop job directly. shows up in chat like any ask
        private Dictionary<string, object> SkyJob(string text)
        {
            if (text.Length == 0 || text.Length > 2000) return HuskJson.Map("ok", false, "error", "bad_text");
            if (!ComputerJobs.Skydive()) return HuskJson.Map("ok", false, "error", "skydive_off");
            Dispatcher.UIThread.Post(delegate
            {
                if (quitting) return;
                Hear(text, false, null, delegate(string line)
                {
                    string said = Hands.NativeWork == null ? "My hands aren't set up here." : Hands.NativeWork(new ToolArguments { Task = line, Asked = line });
                    Brain.Log("skydive", -1, "job ended: " + said);
                    return said;
                }, true);
            });
            return HuskJson.Map("ok", true);
        }
    }
}
