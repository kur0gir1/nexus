using Nexus.App.Interop;

namespace Nexus.App.Tests;

public static class EngineChecks
{
    public static void Run()
    {
        using var engine = new NativeEngine();
        var first = engine.Sample();
        if (first.ObservedAt.Offset != TimeSpan.Zero || first.ObservedAt.Year < 2020)
            throw new Exception("Expected UTC observation time.");
        engine.Dispose();
        engine.Dispose();
        try
        {
            engine.Sample();
            throw new Exception("Disposed engine accepted a request.");
        }
        catch (ObjectDisposedException) { }
        using var reopened = new NativeEngine();
        reopened.Sample();
    }
}
