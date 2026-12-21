using System;
using System.Linq;

namespace DecisionDriven.Report.Acts;

/// <summary>
/// The calls that change something outside the process: a file, another machine, the response
/// being written, another process, a database.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ActsAreProposedFromWhatWasBuilt</c>. An act is where something that outlives the call is
/// changed, and the changes that outlive a call are the ones that leave the process. Memory the
/// process holds - a buffer, a cursor, a cache - is how an act is written.
/// </para>
/// <para>
/// A read is not a write, and the two often go through the same door. An HTTP request is counted
/// where its method is chosen, because <c>SendAsync</c> sends a GET as readily as a POST. A file
/// that is only opened is not counted, because whether it was opened to write is an argument this
/// does not read; the write that follows through <c>RandomAccess</c> or a <c>File</c> member is.
/// </para>
/// </remarks>
internal static class OutsideWrites
{
    private static readonly string[] FileTypes =
    {
        "System.IO.File", "System.IO.Directory", "System.IO.FileStream", "System.IO.RandomAccess",
        "System.IO.FileInfo", "System.IO.DirectoryInfo",
    };

    private static readonly string[] FileReads = { "Read", "Exists", "Get", "Enumerate", "OpenRead", "OpenText", "get_", "Refresh" };

    private static readonly string[] Verbs =
    {
        "Write", "Delete", "Move", "Create", "Send", "Post", "Put", "Upload", "Copy", "Append", "Replace",
        "Flush", "Set", "Start", "Patch", "Kill", "Publish", "Commit", "Complete", "Remove", "Save", "Insert", "Update",
    };

    /// <summary>
    /// What a call changes outside the process, or null: a declared store or integration by its
    /// name where the type is under its prefix, and the catalogue's kind otherwise.
    /// </summary>
    /// <remarks>
    /// A declared prefix opens the catalogue: a member of a type under it whose name starts with a
    /// writing verb is a write, which is how a data library this does not know is named
    /// (<c>MeasuredRules.MeasureInputsAreDeclared</c>).
    /// </remarks>
    internal static string? Kind(string type, string member, Facts.Declarations declared)
    {
        if (declared.For(type) is { } dependency)
        {
            return Kind(type, member) is not null || IsVerb(member) ? dependency.Name : null;
        }

        return Kind(type, member);
    }

    /// <summary>What a call to <paramref name="member"/> of <paramref name="type"/> changes outside the process, or null.</summary>
    internal static string? Kind(string type, string member)
    {
        if (FileTypes.Contains(type, StringComparer.Ordinal))
        {
            if (FileReads.Any(read => member.StartsWith(read, StringComparison.Ordinal)))
            {
                return null;
            }

            if (member == ".ctor")
            {
                return null;
            }

            return member == "OpenWrite" || IsVerb(member) ? "the file system" : null;
        }

        if (type == "System.Net.Http.HttpMethod")
        {
            // The request is a write where a writing method is chosen for it, or one this cannot name.
            return member is "get_Post" or "get_Put" or "get_Delete" or "get_Patch" or ".ctor" or "Parse" ? "the network" : null;
        }

        if (type is "System.Net.Http.HttpClient" or "System.Net.Http.Json.HttpClientJsonExtensions")
        {
            return StartsWithAny(member, "Post", "Put", "Delete", "Patch") ? "the network" : null;
        }

        if (type is "System.Net.Sockets.Socket" or "System.Net.Sockets.UdpClient")
        {
            return member.StartsWith("Send", StringComparison.Ordinal) ? "the network" : null;
        }

        if (type.StartsWith("Microsoft.AspNetCore.Http.", StringComparison.Ordinal) && type.IndexOf("Response", StringComparison.Ordinal) >= 0)
        {
            return IsVerb(member) || member.StartsWith("set_", StringComparison.Ordinal) ? "the response" : null;
        }

        if (type == "System.Diagnostics.Process")
        {
            return member is "Start" or "Kill" ? "another process" : null;
        }

        if (type.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal))
        {
            return member.StartsWith("SaveChanges", StringComparison.Ordinal) || member.StartsWith("ExecuteSql", StringComparison.Ordinal)
                || member.StartsWith("ExecuteUpdate", StringComparison.Ordinal) || member.StartsWith("ExecuteDelete", StringComparison.Ordinal)
                ? "a database"
                : null;
        }

        if (type.EndsWith("Command", StringComparison.Ordinal) && type.IndexOf(".Data.", StringComparison.Ordinal) >= 0)
        {
            return member.StartsWith("ExecuteNonQuery", StringComparison.Ordinal) ? "a database" : null;
        }

        if (type.EndsWith("Transaction", StringComparison.Ordinal) && type.IndexOf(".Data.", StringComparison.Ordinal) >= 0)
        {
            return member.StartsWith("Commit", StringComparison.Ordinal) ? "a database" : null;
        }

        if (type.StartsWith("Azure.", StringComparison.Ordinal) || type.StartsWith("Amazon.", StringComparison.Ordinal)
            || type.StartsWith("Google.Cloud.", StringComparison.Ordinal))
        {
            return IsVerb(member) ? "a cloud service" : null;
        }

        return null;
    }

    private static bool IsVerb(string member) => Verbs.Any(verb => member.StartsWith(verb, StringComparison.Ordinal));

    private static bool StartsWithAny(string member, params string[] prefixes) =>
        prefixes.Any(prefix => member.StartsWith(prefix, StringComparison.Ordinal));
}
