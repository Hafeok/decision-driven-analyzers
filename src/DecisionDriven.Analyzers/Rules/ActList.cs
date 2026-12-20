using System;
using System.Collections.Generic;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// A list of acts: the methods an assembly declares to be its acts, one documentation id a line.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ActsAreListed</c>. Which methods are acts is a property of each method - whether work is
/// handed to it from outside, and whether it changes something outside the process - and a
/// namespace does not hold only those. A list names them one by one, and because a list of several
/// hundred methods is not written by hand, it is a file a tool can propose and a person can read.
/// </para>
/// <para>
/// The format is <c>ddacts 1</c> on the first line, then lines. A line starting with <c>#</c> is a
/// comment. <c>decision &lt;Set&gt;.&lt;Key&gt;</c> names the decision that says these are the
/// acts, and a list without that line is a proposal: it declares nothing. Any other line is a
/// method's documentation id, and what follows a tab on it is a note for the reader.
/// </para>
/// </remarks>
internal sealed class ActList
{
    internal const string Header = "ddacts 1";

    internal const string DecisionPrefix = "decision ";

    private ActList(string? decision, HashSet<string> methods)
    {
        Decision = decision;
        Methods = methods;
    }

    /// <summary>The decision the list cites, or null when it is still a proposal.</summary>
    internal string? Decision { get; }

    /// <summary>The documentation ids of the methods listed.</summary>
    internal HashSet<string> Methods { get; }

    /// <summary>Reads a list, or returns null when the text is not one.</summary>
    internal static ActList? Parse(string text)
    {
        string[] lines = text.Split('\n');

        if (lines.Length == 0 || lines[0].Trim() != Header)
        {
            return null;
        }

        string? decision = null;
        HashSet<string> methods = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim('\r', ' ');

            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line.StartsWith(DecisionPrefix, StringComparison.Ordinal))
            {
                string cited = line.Substring(DecisionPrefix.Length).Trim();
                decision = cited.Length > 0 ? cited : decision;
                continue;
            }

            int tab = line.IndexOf('\t');
            string id = (tab < 0 ? line : line.Substring(0, tab)).Trim();

            if (id.StartsWith("M:", StringComparison.Ordinal))
            {
                methods.Add(id);
            }
        }

        return new ActList(decision, methods);
    }

    /// <summary>
    /// The documentation id of the type a method id is declared on.
    /// </summary>
    /// <remarks>
    /// The parameter list is cut first, because a parameter's type has dots of its own; what is left
    /// ends in the method's name, and a method's name has none (an explicit implementation writes
    /// them as <c>#</c>).
    /// </remarks>
    internal static string? TypeOf(string methodId)
    {
        int parameters = methodId.IndexOf('(');
        string head = parameters < 0 ? methodId : methodId.Substring(0, parameters);
        int dot = head.LastIndexOf('.');

        return dot > 2 ? "T:" + head.Substring(2, dot - 2) : null;
    }
}
