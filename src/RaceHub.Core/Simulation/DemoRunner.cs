using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace RaceHub.Core.Simulation
{
    /// <summary>
    /// Drives a <see cref="DemoSession"/> into a host in real time on a background thread, using the
    /// host's own roster as the demo drivers. Lets a new user check the TV, phone and network setup
    /// without starting a game. Pauses itself while a real game is sending data.
    /// </summary>
    public sealed class DemoRunner : IDisposable
    {
        private readonly RaceHubHost _host;
        private readonly DemoMode _mode;
        private Thread? _thread;
        private volatile bool _running;

        public DemoRunner(RaceHubHost host, DemoMode mode)
        {
            _host = host;
            _mode = mode;
        }

        public bool IsRunning => _running;
        /// <summary>Set by the plugin while a real game is running; the demo holds still meanwhile.</summary>
        public volatile bool Suspended;

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "RaceHub demo" };
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            _thread?.Join(1000);
            _thread = null;
        }

        public void Dispose() => Stop();

        private void Run()
        {
            var roster = _host.GetDrivers();
            var skills = new[] { 0.995, 0.985, 0.975, 0.965, 0.955 };
            var drivers = roster.Drivers.Select((d, i) => new DemoDriver
            {
                Id = d.Id,
                Name = d.Name,
                Code = d.Code,
                Color = d.Color,
                Skill = skills[i % skills.Length],
                Spread = 0.02 + 0.005 * (i % 3),
            }).ToList();
            if (drivers.Count == 0) return;

            // Start with whoever is active.
            int start = Math.Max(0, drivers.FindIndex(d => d.Id == roster.ActiveDriverId));
            drivers = drivers.Skip(start).Concat(drivers.Take(start)).ToList();

            var session = new DemoSession(_mode, drivers, seed: Environment.TickCount);
            session.DriverChangeRequested += d => _host.SetActiveDriver(d.Id);

            const double frame = 1.0 / 60.0;
            var clock = Stopwatch.StartNew();
            double due = 0;
            while (_running)
            {
                if (Suspended)
                {
                    Thread.Sleep(100);
                    due = clock.Elapsed.TotalSeconds;
                    continue;
                }
                double now = clock.Elapsed.TotalSeconds;
                int steps = 0;
                while (due < now && steps < 30)
                {
                    _host.Push(session.Step(frame));
                    due += frame;
                    steps++;
                }
                if (steps >= 30) due = now;
                Thread.Sleep(8);
            }
        }
    }
}
