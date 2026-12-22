using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;

namespace CBSharp.Tests;

// CPU work to prepare retained WPF drawings. No monitor, input, clipboard or GPU timing.
internal static class WheelMeasurements
{
    internal static int Run()
    {
        // Creating the application registers the pack:// scheme used by the bundled fonts.
        var app = new App();
        app.InitializeComponent();
        var dial = new Wheel();
        void Layout()
        {
            var size = new Size(dial.Width, dial.Height);
            dial.Measure(size);
            dial.Arrange(new Rect(size));
        }
        void Measure(string name, Action<int> run, int iterations = 240)
        {
            for (int i = 0; i < 24; i++) { run(i); Layout(); }
            var times = new double[iterations];
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++)
            {
                var now = Stopwatch.GetTimestamp();
                run(i);
                Layout();
                times[i] = Stopwatch.GetElapsedTime(now).TotalMicroseconds;
            }
            long bytes = (GC.GetAllocatedBytesForCurrentThread() - start) / iterations;
            Array.Sort(times);
            Console.WriteLine($"{name,-22} median {times[iterations / 2]:F1} us  p95 {times[iterations * 95 / 100]:F1} us  {bytes} B/op");
        }
        var library = Library.Starter();
        var direct = library with { Layout = MenuLayout.Direct };
        Measure("direct reset", _ => dial.Reset(direct));
        Measure("direct hover", i => dial.Select(i % 6));
        dial.Reset(library);
        Measure("folder change", i => dial.Expand(i % 3));
        Measure("leaf hover", i => dial.Select(MenuModel.Leaf(dial.Active, i % 3)));
        dial.Reset(library with { Layout = MenuLayout.Map });
        Measure("map hover", i => dial.Select(MenuModel.Leaf(1, i % 3)));
        var large = library with { Items = Enumerable.Range(0, 10000).Select(i =>
            new Clip(Guid.NewGuid(), $"Entry {i}", "test", $"Folder {i % 40}")).ToList() };
        Measure("10k entries reset", _ => dial.Reset(large), 48);
        GC.KeepAlive(app);
        return 0;
    }
}
