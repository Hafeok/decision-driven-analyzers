namespace Sample.Layer1;

/// <summary>
/// A journal kept in a file.
/// </summary>
/// <remarks>
/// The subject of the single responsibility measures' sample. <see cref="Append"/> writes a file,
/// and nothing in the samples calls it, so <c>decisiondriven-report facts</c> reads it as an act. It
/// also counts the lines on the instance and returns nothing, which is an unreturned change. The
/// conforming build declares no acts and sets no tolerance, and says nothing; the violating build
/// reads the facts under a tolerance in <c>samples/Consumer/measures/</c>, and reports DD0029 here.
/// </remarks>
internal sealed class Journal
{
    private int lines;

    /// <summary>
    /// Gets the number of lines appended.
    /// </summary>
    internal int Lines => lines;

    /// <summary>
    /// Appends a line to the journal.
    /// </summary>
    /// <param name="path">The journal's file.</param>
    /// <param name="line">The line.</param>
    internal void Append(string path, string line)
    {
        System.IO.File.AppendAllText(path, line);
        lines++;
    }
}
