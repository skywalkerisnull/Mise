namespace Mise.Server.Plans;

/// <summary>How many portions a planned freezer meal holds once who's eating changes.</summary>
public static class FreezerPortions
{
    /// <summary>
    /// The portions to hold for <paramref name="target"/>: fewer eaters put the spare back; more take what's left in
    /// the batch, as far as it goes. Never below nothing.
    /// </summary>
    /// <param name="taken">What the meal holds now.</param>
    /// <param name="target">What who's eating needs.</param>
    /// <param name="inBatch">What's left in the batch.</param>
    public static int Adjust(int taken, int target, int inBatch) =>
        target <= taken
            ? Math.Max(0, target)
            : taken + Math.Min(target - taken, Math.Max(0, inBatch));
}
