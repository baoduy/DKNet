using System.Text;

namespace Svc.BlobStorage.Tests.Fixtures;

/// <summary>
///     One caller's outcome in a <see cref="ConcurrentSaveRace" />: the bytes it tried to store, the name its save
///     returned, and the exception it got instead (<c>null</c> when the save returned normally).
/// </summary>
public sealed record SaveAttempt(byte[] Payload, string? SavedName, Exception? Error);

/// <summary>
///     Races several <see cref="IBlobService.SaveAsync(BlobDetails.BlobData, CancellationToken)" /> calls for one new
///     blob name with <c>Overwrite = false</c>. Every caller waits on a shared start gate that opens only once all
///     callers are running, so the saves are released together, and each caller sends a distinct payload so the
///     stored bytes identify the winner.
/// </summary>
public static class ConcurrentSaveRace
{
    #region Fields

    /// <summary>Number of concurrent callers per race (DRK-2643 §8: at least 8).</summary>
    public const int Callers = 16;

    /// <summary>
    ///     Independent races per test, each on its own new name. One race on the check-then-act code can, by
    ///     scheduling luck, let every loser reach the existence check after the winner wrote; several in a row make
    ///     that luck too improbable to turn a test green.
    /// </summary>
    public const int Rounds = 5;

    #endregion

    #region Methods

    public static async Task<SaveAttempt[]> RunAsync(IBlobService service, string name)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = 0;

        var attempts = Enumerable.Range(0, Callers).Select(caller => Task.Run(async () =>
        {
            // A 256 KB payload keeps each write open long enough for the racing callers to overlap it.
            var payload = Encoding.UTF8.GetBytes($"caller-{caller:D2}|" + new string((char)('a' + caller), 256 * 1024));

            if (Interlocked.Increment(ref ready) == Callers) gate.SetResult();
            await gate.Task;

            try
            {
                var saved = await service.SaveAsync(new BlobDetails.BlobData(name, new BinaryData(payload))
                    { Overwrite = false, Type = BlobTypes.File });
                return new SaveAttempt(payload, saved, null);
            }
            catch (Exception ex)
            {
                return new SaveAttempt(payload, null, ex);
            }
        }));

        return await Task.WhenAll(attempts);
    }

    /// <summary>
    ///     Asserts DRK-2643 R1: exactly one caller's save returned <paramref name="name" />, and every other caller
    ///     got exactly <see cref="InvalidOperationException" /> with <paramref name="loserMessage" />.
    /// </summary>
    /// <returns>The winning attempt, whose payload must be the stored content (R2).</returns>
    public static SaveAttempt ShouldHaveSingleWinner(this SaveAttempt[] attempts, string name, string loserMessage)
    {
        var outcomes = string.Join(", ", attempts.Select(a => a.Error?.GetType().Name ?? "saved"));

        var winners = attempts.Where(a => a.Error is null).ToList();
        winners.Count.ShouldBe(1, $"exactly one concurrent save must win; outcomes: {outcomes}");
        winners[0].SavedName.ShouldBe(name);

        foreach (var loser in attempts.Where(a => a.Error is not null))
            loser.Error.ShouldBeOfType<InvalidOperationException>($"outcomes: {outcomes}")
                .Message.ShouldBe(loserMessage);

        return winners[0];
    }

    #endregion
}
