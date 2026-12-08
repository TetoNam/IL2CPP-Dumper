using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Il2CppDumper.Live
{
    /// <summary>
    /// Keeps values at what the user set: every interval each frozen value is read and written back when the game changed
    /// it. A value whose object vanished is released (and reported); when the game exits, everything is released.
    /// </summary>
    public sealed class FreezeList : IDisposable
    {
        private readonly LiveObjects objects;
        private readonly IProcessMemory mem;
        private readonly object gate = new();
        private readonly List<(LiveValue Value, string Text, string Expected)> frozen = [];
        private readonly CancellationTokenSource stop = new();
        private readonly Task loop;

        public FreezeList(LiveObjects objects, IProcessMemory mem, TimeSpan? interval = null)
        {
            this.objects = objects;
            this.mem = mem;
            loop = RunAsync(interval ?? TimeSpan.FromMilliseconds(100), stop.Token);
        }

        /// <summary>The value (with the reason, Korean) when it was released because its object vanished.</summary>
        public event Action<LiveValue, string> Released;

        public event Action GameExited;

        public IReadOnlyCollection<LiveValue> Frozen
        {
            get
            {
                lock (gate)
                {
                    return frozen.Select(f => f.Value).ToList();
                }
            }
        }

        /// <returns>Null when frozen; else why the first write failed (nothing is frozen then).</returns>
        public string Freeze(LiveValue value, string text)
        {
            var error = objects.Write(value, text);
            if (error != null && error != LiveObjects.Overwritten)
            {
                return error;
            }
            var expected = objects.Text(value);
            lock (gate)
            {
                frozen.RemoveAll(f => Key(f.Value) == Key(value));
                frozen.Add((value, text, expected));
            }
            return null;
        }

        /// <summary>A freeze is the place and the kind of value: a row read again later (new text, new type objects) is the same freeze.</summary>
        private static (ulong, LiveKind, int) Key(LiveValue v) => (v.Target.Address, v.Field.Type.Kind, v.Field.Type.Size);

        public bool IsFrozen(LiveValue value)
        {
            lock (gate)
            {
                return frozen.Any(f => Key(f.Value) == Key(value));
            }
        }

        public void Unfreeze(LiveValue value)
        {
            lock (gate)
            {
                frozen.RemoveAll(f => Key(f.Value) == Key(value));
            }
        }

        private async Task RunAsync(TimeSpan interval, CancellationToken token)
        {
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    Tick();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void Tick()
        {
            (LiveValue Value, string Text, string Expected)[] items;
            lock (gate)
            {
                items = frozen.ToArray();
            }
            if (items.Length == 0)
            {
                return;
            }
            if (mem.HasExited)
            {
                lock (gate)
                {
                    frozen.Clear();
                }
                GameExited?.Invoke();
                return;
            }
            foreach (var item in items)
            {
                if (objects.Text(item.Value) == item.Expected)
                {
                    continue;
                }
                var error = objects.Write(item.Value, item.Text);
                if (error != null && error != LiveObjects.Overwritten)
                {
                    Unfreeze(item.Value);
                    Released?.Invoke(item.Value, error);
                }
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            try
            {
                loop.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
            }
            stop.Dispose();
        }
    }
}
