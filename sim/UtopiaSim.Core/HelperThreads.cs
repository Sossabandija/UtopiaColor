using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace UtopiaSim;

/// <summary>
/// Hilos ayudantes de <see cref="Simulation.UseHelperThreads"/> (la grilla, las búsquedas y la física). Sus trabajos
/// son cortos (decenas de µs) y llegan miles de veces por segundo, así que entre uno y otro esperan girando ~1 ms antes
/// de dormir: con Parallel.For, despertar hilos del ThreadPool en cada tick costaba más de lo que ahorraba. Hay un
/// grupo para todo el proceso (con 4 procesadores o más), y lo usa una simulación a la vez: si otra lo está usando, esa
/// hace todo como siempre.
/// </summary>
internal sealed class HelperThreads
{
    static readonly Lazy<HelperThreads?> shared = new(() => HelperCount() is int n and > 0 ? new HelperThreads(n) : null);

    /// <summary>Los ayudantes del proceso, o null si hay menos de 4 procesadores.</summary>
    public static HelperThreads? Shared => shared.Value;

    /// <summary>
    /// Cuántos: uno por cada 4 procesadores, hasta 4 (con 12, 3). Con más no ganaba (de 3 a 4, nada; con 6, más lento):
    /// girando le quitan su núcleo al hilo de la simulación (y en el juego, al de la pantalla).
    /// </summary>
    static int HelperCount()
    {
        int p = Environment.ProcessorCount;
        return p >= 8 ? Math.Min(4, p / 4) : p >= 4 ? 1 : 0;
    }

    static readonly long SpinTicks = Stopwatch.Frequency / 1000; // ~1 ms girando antes de dormir

    readonly object gate = new();
    Action<int>? work;
    int round, remaining, sleeping, busy;
    volatile ExceptionDispatchInfo? error;

    HelperThreads(int count)
    {
        Count = count;
        for (int k = 0; k < count; k++)
        {
            int helper = k;
            new Thread(() => Loop(helper)) { IsBackground = true, Name = $"UtopiaSim: ayudante {helper + 1}" }.Start();
        }
    }

    public int Count { get; }

    /// <summary>¿Falló alguno en esta vuelta? (<see cref="Finish"/> lanza el error.)</summary>
    public bool Failed => error != null;

    /// <summary>Los reserva para una simulación; false si los está usando otra.</summary>
    public bool TryAcquire() => Interlocked.CompareExchange(ref busy, 1, 0) == 0;

    /// <summary>Cada ayudante corre <paramref name="body"/>(su número, de 0 a Count − 1). Vuelve enseguida.</summary>
    public void Start(Action<int> body)
    {
        work = body;
        Volatile.Write(ref remaining, Count);
        lock (gate)
        {
            round++;
            if (sleeping > 0) Monitor.PulseAll(gate);
        }
    }

    /// <summary>Espera a que terminen todos, los libera y, si uno falló, lanza su error.</summary>
    public void Finish()
    {
        var spin = new SpinWait();
        while (Volatile.Read(ref remaining) > 0) spin.SpinOnce(sleep1Threshold: -1);
        work = null; // que no retenga a la simulación
        var failed = error;
        error = null;
        Volatile.Write(ref busy, 0);
        failed?.Throw();
    }

    void Loop(int helper)
    {
        int seen = 0;
        while (true)
        {
            long since = Stopwatch.GetTimestamp();
            while (Volatile.Read(ref round) == seen)
            {
                if (Stopwatch.GetTimestamp() - since < SpinTicks)
                {
                    Thread.SpinWait(20);
                    continue;
                }
                lock (gate)
                {
                    if (round == seen)
                    {
                        sleeping++;
                        Monitor.Wait(gate);
                        sleeping--;
                    }
                }
                since = Stopwatch.GetTimestamp();
            }
            seen = Volatile.Read(ref round);
            try
            {
                work!(helper);
            }
            catch (Exception e)
            {
                error ??= ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                Interlocked.Decrement(ref remaining);
            }
        }
    }
}
