using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Analyzers.Rules;
using DecisionDriven.Report.Acts;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// Single responsibility as measures: of the acts that write, how many return what they changed,
/// write one thing, keep concerns out, and say how they ended; and of the things written, how many
/// are written from one slice.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.SingleResponsibilityIsMeasured</c>. The act rules (DD0024 to DD0027) answer
/// these questions at each act while it is written. A tolerance is about the share across an
/// assembly, and a share needs its denominator: the acts that write, which no diagnostic counts.
/// These measures count both, from what was built, so a decision can set a tolerance on them and
/// DD0029 to DD0031 report against it.
/// </para>
/// <para>
/// What is read is narrower than what the rules read, because a built assembly keeps less than a
/// compilation. A write is a store to an instance field, or a call to a property setter, of the
/// act's own instance or of a type the act takes as a parameter or keeps in a field; or a write
/// outside the process (<see cref="OutsideWrites"/>). A call on a collection is not read, because
/// what it was called on is not in the instruction. A private method's writes are its caller's.
/// </para>
/// </remarks>
internal static class ActMeasures
{
    internal const string UnreturnedChange = "acts.unreturned-change";

    internal const string WriteSpread = "acts.write-spread";

    internal const string MixedConcern = "acts.mixed-concern";

    internal const string UnstatedOutcome = "acts.unstated-outcome";

    internal const string SliceScatter = "acts.slice-scatter";

    internal const string Unobserved = "acts.unobserved";

    internal const string ToleranceGap = "acts.tolerance-gap";

    internal const string UnretriedDependency = "acts.unretried-dependency";

    internal const string InlineDependencies = "acts.inline-dependencies";

    private static readonly string[] NoResult = { "System.Void", "System.Threading.Tasks.Task", "System.Threading.Tasks.ValueTask" };

    private static readonly string[] ExemptThrows =
    {
        "System.Diagnostics.UnreachableException", "System.NotImplementedException", "System.NotSupportedException",
    };

    /// <summary>What the bodies written in one method do, lambdas and state machines included.</summary>
    private sealed class Body
    {
        internal bool OwnWrite { get; set; }

        internal HashSet<string> OtherWrites { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal SortedSet<string> Outside { get; } = new SortedSet<string>(StringComparer.Ordinal);

        internal bool OutsideWrite => Outside.Count > 0;

        /// <summary>The members of other types the body calls: where a dependency is reached.</summary>
        internal HashSet<ActProposal.Key> Calls { get; } = new HashSet<ActProposal.Key>();

        internal SortedSet<string> Concerns { get; } = new SortedSet<string>(StringComparer.Ordinal);

        internal bool Throws { get; set; }

        internal HashSet<string> SameTypeCalls { get; } = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// The acts to measure: the lists <c>--acts</c> names, or the proposed ones when it names none.
    /// </summary>
    /// <remarks>
    /// A list is read here whether or not it cites a decision. Measuring is not declaring: nothing
    /// is reported from a measure until a decision sets a tolerance on it.
    /// </remarks>
    internal static HashSet<string>? ActsToMeasure(
        ActProposal.Reading reading,
        FactsOptions options,
        TextWriter errors)
    {
        HashSet<string> acts = new HashSet<string>(StringComparer.Ordinal);

        if (options.Acts.Count == 0)
        {
            foreach (ActProposal.Proposed proposed in reading.Acts.Where(act => act.Contracts <= options.Within))
            {
                acts.UnionWith(proposed.Ids);
            }

            return acts;
        }

        foreach (string path in options.Acts)
        {
            IEnumerable<string> files = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*.ddacts").OrderBy(f => f, StringComparer.Ordinal)
                : new[] { path };

            foreach (string file in files)
            {
                if (!File.Exists(file) || ActList.Parse(File.ReadAllText(file)) is not { } list)
                {
                    errors.WriteLine("Not a list of acts: " + file);
                    return null;
                }

                acts.UnionWith(list.Methods);
            }
        }

        return acts;
    }

    /// <summary>Writes the five measures for every assembly read, and a site for each finding.</summary>
    /// <remarks>
    /// <paramref name="handsOver"/> holds the methods that reach a write outside the process within
    /// the distance that makes the write their own: they write, though the instruction that does it
    /// is in what they call.
    /// </remarks>
    internal static void Compute(
        IReadOnlyList<LoadedAssembly> assemblies,
        FactsFile facts,
        ISet<string> baseline,
        ISet<string> acts,
        ISet<string> handsOver,
        ActProposal.Reading reading,
        Wiring wiring,
        FactsOptions options)
    {
        IReadOnlySet<ActProposal.Key> reaching = reading.Reaching;
        facts.Decide[UnreturnedChange] = "return what the act changed, in the result it returns";
        facts.Decide[WriteSpread] = "give each thing its own act";
        facts.Decide[MixedConcern] = "move the concern to an act of its own around this one";
        facts.Decide[UnstatedOutcome] = "return a result that says how the act ended";
        facts.Decide[SliceScatter] = "write the thing from one slice, and let the others ask that slice";
        facts.Decide[Unobserved] = "record what the act did, in an act of its own around this one";
        facts.Decide[UnretriedDependency] = "retry what is transient, around the act or where the client is wired";
        facts.Decide[InlineDependencies] = "take a dependency out of the act, behind a transaction, an outbox or a queue";
        facts.Decide[ToleranceGap] = "retry what is transient, and take what cannot stay inline behind a transaction, an outbox or a queue";

        // Every written type, by the name a signature gives it, with the assembly that defines it.
        Dictionary<string, string> written = new Dictionary<string, string>(StringComparer.Ordinal);
        HashSet<Members.TypeKey> writtenKeys = new HashSet<Members.TypeKey>();

        foreach (LoadedAssembly assembly in assemblies)
        {
            foreach (TypeDefinitionHandle handle in assembly.Reader.TypeDefinitions)
            {
                if (Types.IsWritten(assembly.Reader, handle))
                {
                    written[TypeNames.Of(assembly.Reader, handle, '.')] = assembly.Name;
                    writtenKeys.Add(new Members.TypeKey(assembly.Name, TypeNames.Of(assembly.Reader, handle)));
                }
            }
        }

        // Contracts, who implements each, and what every type keeps in its fields: a decorator is an
        // implementer of a contract that also holds one.
        HashSet<Members.TypeKey> contracts = new HashSet<Members.TypeKey>();
        Dictionary<Members.TypeKey, List<Members.TypeKey>> implementers = new Dictionary<Members.TypeKey, List<Members.TypeKey>>();
        Dictionary<Members.TypeKey, List<Members.TypeKey>> implemented = new Dictionary<Members.TypeKey, List<Members.TypeKey>>();
        Dictionary<Members.TypeKey, HashSet<string>> fields = new Dictionary<Members.TypeKey, HashSet<string>>();
        Dictionary<string, string> roots = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;
            string? root = null;

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                if (!Types.IsWritten(reader, handle))
                {
                    continue;
                }

                TypeDefinition type = reader.GetTypeDefinition(handle);
                Members.TypeKey key = new Members.TypeKey(assembly.Name, TypeNames.Of(reader, handle));

                if (type.GetDeclaringType().IsNil)
                {
                    root = CommonNamespace(root, reader.GetString(type.Namespace));
                }

                if (Types.IsInterface(type))
                {
                    contracts.Add(key);
                }

                fields[key] = new HashSet<string>(type.GetFields().Select(f => Head(DocumentationIds.FieldType(reader, f))), StringComparer.Ordinal);

                foreach (InterfaceImplementationHandle implementation in type.GetInterfaceImplementations())
                {
                    if (Members.OwnerOf(assembly, reader.GetInterfaceImplementation(implementation).Interface) is { } contract)
                    {
                        Add(implementers, contract, key);
                        Add(implemented, key, contract);
                    }
                }
            }

            roots[assembly.Name] = root ?? string.Empty;
        }

        Dictionary<ActProposal.Key, Body> bodies = new Dictionary<ActProposal.Key, Body>();
        HashSet<ActProposal.Key> instance = new HashSet<ActProposal.Key>();
        HashSet<ActProposal.Key> notPrivate = new HashSet<ActProposal.Key>();

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                MethodDefinition method = reader.GetMethodDefinition(handle);
                ActProposal.Key owner = ActProposal.Owner(assembly, method);

                if (reader.GetString(method.Name).IndexOf('<') < 0)
                {
                    if ((method.Attributes & MethodAttributes.Static) == 0)
                    {
                        instance.Add(owner);
                    }

                    if ((method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Private)
                    {
                        notPrivate.Add(owner);
                    }
                }

                if (assembly.Body(method) is { } il)
                {
                    if (!bodies.TryGetValue(owner, out Body? body))
                    {
                        bodies[owner] = body = new Body();
                    }

                    Read(assembly, il, owner, body, writtenKeys, options);
                }
            }
        }

        // slice scatter: thing -> the namespaces whose acts write it.
        Dictionary<string, SortedSet<string>> slices = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        Dictionary<string, int[]> counts = new Dictionary<string, int[]>(StringComparer.Ordinal);

        foreach (LoadedAssembly assembly in assemblies.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            MetadataReader reader = assembly.Reader;
            HashSet<string> results = DeclaredResults(reader);

            // unreturned, spread, mixed, unstated: sites then opportunities; then unobserved and the
            // tolerance gap, sites then opportunities each.
            int[] tally = new int[14];
            counts[assembly.Name] = tally;

            foreach (TypeDefinitionHandle typeHandle in reader.TypeDefinitions.OrderBy(h => TypeNames.Of(reader, h), StringComparer.Ordinal))
            {
                TypeDefinition type = reader.GetTypeDefinition(typeHandle);
                Members.TypeKey typeKey = new Members.TypeKey(assembly.Name, TypeNames.Of(reader, typeHandle));
                string typeName = TypeNames.Of(reader, typeHandle, '.');
                HashSet<string>? held = null;

                foreach (MethodDefinitionHandle handle in type.GetMethods())
                {
                    string id = DocumentationIds.Method(reader, handle);

                    if (!acts.Contains(id) || Sources.IsGenerated(assembly, handle))
                    {
                        continue;
                    }

                    MethodDefinition method = reader.GetMethodDefinition(handle);
                    ActProposal.Key key = new ActProposal.Key(typeKey, reader.GetString(method.Name));
                    Body all = Gather(key, bodies, notPrivate);

                    held ??= FieldTypes(reader, type, written);
                    ImmutableArray<string> parameters = DocumentationIds.ParameterTypes(reader, handle);
                    string returns = DocumentationIds.ReturnType(reader, handle);
                    bool isInstance = (method.Attributes & MethodAttributes.Static) == 0;

                    // What the act holds: its parameters, and what its instance keeps in fields.
                    HashSet<string> through = new HashSet<string>(parameters.Select(Head), StringComparer.Ordinal);
                    List<string> things = all.OtherWrites
                        .Where(thing => thing != typeName && (through.Contains(thing) || held.Contains(thing)))
                        .OrderBy(thing => thing, StringComparer.Ordinal)
                        .ToList();

                    bool own = all.OwnWrite && isInstance;
                    List<string> viaParameter = things.Where(through.Contains).ToList();

                    if (!isInstance && all.OwnWrite && through.Contains(typeName))
                    {
                        // A static method that stores to a field of its own type was handed the instance.
                        things.Add(typeName);
                        viaParameter.Add(typeName);
                    }
                    else if (own)
                    {
                        things.Insert(0, typeName);
                    }

                    bool byReference = ByReference(reader, method, parameters, returns);
                    bool writes = things.Count > 0 || all.OutsideWrite || handsOver.Contains(id);
                    string name = Display(id);

                    void Site(string measure, string finding) =>
                        facts.Sites.Add(new SiteFact(
                            measure,
                            assembly.Name,
                            isNew: !baseline.Contains(UnusedMembers.Key(measure, assembly.Name, id)),
                            id,
                            finding));

                    if (writes || byReference)
                    {
                        tally[4]++;

                        string? unreturned =
                            own && NoResult.Contains(returns, StringComparer.Ordinal) ? "'" + name + "' changes its own state and returns nothing"
                            : byReference ? "'" + name + "' hands a change back through a by-reference parameter"
                            : viaParameter.Count > 0 ? "'" + name + "' changes '" + Short(viaParameter[0]) + "' through its parameter"
                            : null;

                        if (unreturned is not null)
                        {
                            tally[0]++;
                            Site(UnreturnedChange, unreturned);
                        }
                    }

                    if (writes)
                    {
                        tally[5]++;
                        tally[6]++;

                        if (things.Count > 1)
                        {
                            tally[1]++;
                            Site(WriteSpread, "'" + name + "' writes " + things.Count + " things: " + string.Join(", ", things.Select(Short)));
                        }

                        if (all.Concerns.Count > 0)
                        {
                            tally[2]++;
                            Site(MixedConcern, "'" + name + "' writes, and carries " + string.Join(" and ", all.Concerns) + " inline");
                        }

                        string slice = options.Declared.SliceOf(Namespace(typeName))
                            ?? Slice(roots[assembly.Name], Namespace(typeName), options.SliceDepth);
                        foreach (string thing in things)
                        {
                            if (!slices.TryGetValue(thing, out SortedSet<string>? writers))
                            {
                                slices[thing] = writers = new SortedSet<string>(StringComparer.Ordinal);
                            }

                            writers.Add(slice);
                        }
                    }

                    if (writes)
                    {
                        // Observed where the act records it itself, which is the wrong place and still
                        // a record, or where a decorator of its contract does.
                        tally[9]++;
                        bool tolerated = all.Concerns.Contains("tolerance");
                        bool observed = all.Concerns.Contains("observability");

                        foreach (Body around in Decorators(typeKey, key.Name, implemented, implementers, fields, bodies, notPrivate))
                        {
                            observed |= around.Concerns.Contains("observability");
                            tolerated |= around.Concerns.Contains("tolerance");
                        }

                        // What the act reaches outside the process, itself or through what it calls.
                        SortedSet<string> reached = new SortedSet<string>(all.Outside, StringComparer.Ordinal);

                        if (reading.Kinds.TryGetValue(key, out SortedSet<string>? through0))
                        {
                            reached.UnionWith(through0);
                        }

                        // Recorded by the host where every kind of write the act reaches is one
                        // that something wired records.
                        observed |= reached.Count > 0 && reached.IsSubsetOf(wiring.Observed(assembly.Name));

                        if (!observed)
                        {
                            tally[8]++;
                            Site(Unobserved, "'" + name + "' writes, and nothing that was read records what it did");
                        }

                        // What the act needs to answer for it to succeed: each contract it calls that
                        // reaches a write, and each kind of thing outside the process it writes itself.
                        // A declared store or integration is one dependency however many types reach it.
                        Dictionary<string, Declarations.Dependency?> needs = new Dictionary<string, Declarations.Dependency?>(StringComparer.Ordinal);
                        HashSet<string> wired = new HashSet<string>(StringComparer.Ordinal);
                        ISet<string> retriedKinds = wiring.Retried(assembly.Name);
                        bool Wired(string kind) => retriedKinds.Contains(kind) || Wiring.RetriesByDefault(kind);

                        foreach (string kind in all.Outside)
                        {
                            needs[kind] = options.Declared.Dependencies.FirstOrDefault(dependency => dependency.Name == kind);

                            if (Wired(kind))
                            {
                                wired.Add(kind);
                            }
                        }

                        foreach (IGrouping<Members.TypeKey, ActProposal.Key> contract in all.Calls
                            .Where(call => contracts.Contains(call.Type) && reaching.Contains(call))
                            .GroupBy(call => call.Type))
                        {
                            Declarations.Dependency? known = options.Declared.For(contract.Key.FullName.Replace('+', '.'));
                            string dependency = known?.Name ?? contract.Key.FullName;
                            needs[dependency] = known;

                            // Retried where every kind of write the called members reach is.
                            if (contract.SelectMany(call => reading.Kinds[call]).All(Wired))
                            {
                                wired.Add(dependency);
                            }
                        }

                        if (needs.Count > 0)
                        {
                            tally[11]++;
                            double expected = 1;
                            double atBest = 1;
                            bool onDefaults = options.NumbersOnDefaults;
                            int retried = 0;
                            List<string> bare = new List<string>();

                            foreach (KeyValuePair<string, Declarations.Dependency?> need in needs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                            {
                                Declarations.Dependency? known = need.Value;

                                // An uptime nobody validated never raises the expectation.
                                double uptime = known?.Uptime is { } said
                                    ? (known.Validated ? said : Math.Min(said, options.Uptime))
                                    : options.Uptime;
                                bool again = tolerated || known?.Retries == true || wired.Contains(need.Key);
                                onDefaults &= known?.Uptime is null && options.UptimeOnDefault;
                                retried += again ? 1 : 0;
                                expected *= uptime * (1 - Math.Pow(options.TransientError, again ? 2 : 1));
                                atBest *= uptime * (1 - Math.Pow(options.TransientError, 2));

                                if (!again)
                                {
                                    bare.Add(need.Key.IndexOf(' ') < 0 ? Short(need.Key) : need.Key);
                                }
                            }

                            string defaults = onDefaults ? ", on default inputs" : string.Empty;

                            if (bare.Count > 0)
                            {
                                tally[12]++;
                                Site(UnretriedDependency, "'" + name + "' needs " + string.Join(", ", bare) + ", and nothing that was read retries it");
                            }

                            if (atBest < options.RequiredSuccess)
                            {
                                tally[13]++;
                                Site(
                                    InlineDependencies,
                                    "'" + name + "' needs " + needs.Count + " dependencies inline: " + Percent(atBest) + " expected with every one retried, against "
                                    + Percent(options.RequiredSuccess) + " required" + defaults);
                            }

                            if (expected < options.RequiredSuccess)
                            {
                                tally[10]++;
                                int dependencies = needs.Count;
                                Site(
                                    ToleranceGap,
                                    "'" + name + "' needs " + dependencies + (dependencies == 1 ? " dependency" : " dependencies") + " inline, "
                                    + (retried == dependencies ? "retried" : retried == 0 ? "with no retry seen" : retried + " retried")
                                    + ": " + Percent(expected) + " expected against "
                                    + Percent(options.RequiredSuccess) + " required" + defaults);
                            }
                        }
                    }

                    if (writes || all.Throws)
                    {
                        tally[7]++;

                        if (all.Throws && !results.Contains(Head(Unwrapped(returns))))
                        {
                            tally[3]++;
                            Site(UnstatedOutcome, "'" + name + "' ends by throwing, and what it returns does not say how it ended");
                        }
                    }
                }
            }
        }

        // Slice scatter is counted where the thing is defined.
        Dictionary<string, int[]> scatter = assemblies.ToDictionary(a => a.Name, _ => new int[2], StringComparer.Ordinal);

        foreach (KeyValuePair<string, SortedSet<string>> thing in slices.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!written.TryGetValue(thing.Key, out string? home))
            {
                continue;
            }

            scatter[home][1]++;

            if (thing.Value.Count > 1)
            {
                scatter[home][0] += thing.Value.Count - 1;
                string symbol = "T:" + thing.Key;
                facts.Sites.Add(new SiteFact(
                    SliceScatter,
                    home,
                    isNew: !baseline.Contains(UnusedMembers.Key(SliceScatter, home, symbol)),
                    symbol,
                    "'" + thing.Key + "' is written from " + thing.Value.Count + " slices: " + string.Join(", ", thing.Value)));
            }
        }

        foreach (LoadedAssembly assembly in assemblies.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            int[] tally = counts[assembly.Name];
            facts.Measures.Add(new MeasureFact(UnreturnedChange, assembly.Name, tally[0], tally[4], 0));
            facts.Measures.Add(new MeasureFact(WriteSpread, assembly.Name, tally[1], tally[5], 0));
            facts.Measures.Add(new MeasureFact(MixedConcern, assembly.Name, tally[2], tally[6], 0));
            facts.Measures.Add(new MeasureFact(UnstatedOutcome, assembly.Name, tally[3], tally[7], 0));
            facts.Measures.Add(new MeasureFact(SliceScatter, assembly.Name, scatter[assembly.Name][0], scatter[assembly.Name][1], 0));
            facts.Measures.Add(new MeasureFact(Unobserved, assembly.Name, tally[8], tally[9], 0));
            facts.Measures.Add(new MeasureFact(ToleranceGap, assembly.Name, tally[10], tally[11], 0));
            facts.Measures.Add(new MeasureFact(UnretriedDependency, assembly.Name, tally[12], tally[11], 0));
            facts.Measures.Add(new MeasureFact(InlineDependencies, assembly.Name, tally[13], tally[11], 0));
        }
    }

    private static void Read(
        LoadedAssembly assembly,
        MethodBodyBlock il,
        ActProposal.Key owner,
        Body body,
        HashSet<Members.TypeKey> written,
        FactsOptions options)
    {
        MetadataReader reader = assembly.Reader;
        bool constructing = owner.Name is ".ctor" or ".cctor";
        (int Code, EntityHandle Token) previous = default;

        foreach ((int code, EntityHandle token) in Il.Instructions(il))
        {
            // throw: counted unless what is thrown was just made and is one of the exempt kinds.
            if (code == 0x7A)
            {
                string? thrown = previous.Code == 0x73 && !previous.Token.IsNil && Members.Called(assembly, previous.Token) is ({ } type, _)
                    ? type.FullName
                    : null;

                if (thrown is null || !Exempt(thrown))
                {
                    body.Throws = true;
                }
            }

            // stfld
            if (code == 0x7D && !constructing && FieldOwner(assembly, token) is { } fieldOwner)
            {
                Wrote(fieldOwner, owner, body, written);
            }

            if (code is 0x28 or 0x6F && !token.IsNil && Members.Called(assembly, token) is ({ } calledType, { } calledName))
            {
                if (calledName.StartsWith("set_", StringComparison.Ordinal) && !constructing)
                {
                    Wrote(calledType, owner, body, written);
                }
                else if (calledType.Equals(owner.Type))
                {
                    body.SameTypeCalls.Add(calledName);
                }
                else
                {
                    body.Calls.Add(new ActProposal.Key(calledType, calledName));
                }

                if (DeclaredWrites.Kind(calledType.FullName, calledName, options.Declared) is { } kind)
                {
                    body.Outside.Add(kind);
                }

                if (Concern(calledType.FullName, options) is { } concern)
                {
                    body.Concerns.Add(concern);
                }
            }

            previous = (code, token);
        }
    }

    private static void Wrote(Members.TypeKey target, ActProposal.Key owner, Body body, HashSet<Members.TypeKey> written)
    {
        // A closure or a state machine is the method's own locals, not a thing.
        if (target.FullName.IndexOf('<') >= 0)
        {
            return;
        }

        if (target.Equals(owner.Type))
        {
            body.OwnWrite = true;
        }
        else if (written.Contains(target))
        {
            body.OtherWrites.Add(target.FullName.Replace('+', '.'));
        }
    }

    /// <summary>An act's own bodies and those of the private methods of its type it calls.</summary>
    private static Body Gather(ActProposal.Key key, Dictionary<ActProposal.Key, Body> bodies, HashSet<ActProposal.Key> notPrivate)
    {
        Body all = new Body();
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal) { key.Name };
        Queue<string> work = new Queue<string>();
        work.Enqueue(key.Name);

        while (work.Count > 0)
        {
            if (!bodies.TryGetValue(new ActProposal.Key(key.Type, work.Dequeue()), out Body? body))
            {
                continue;
            }

            all.OwnWrite |= body.OwnWrite;
            all.Outside.UnionWith(body.Outside);
            all.Calls.UnionWith(body.Calls);
            all.Throws |= body.Throws;
            all.OtherWrites.UnionWith(body.OtherWrites);
            all.Concerns.UnionWith(body.Concerns);

            foreach (string called in body.SameTypeCalls)
            {
                // A private method is how an act is written; anything else is an act of its own.
                if (!notPrivate.Contains(new ActProposal.Key(key.Type, called)) && seen.Add(called))
                {
                    work.Enqueue(called);
                }
            }
        }

        return all;
    }

    private static Members.TypeKey? FieldOwner(LoadedAssembly assembly, EntityHandle token)
    {
        MetadataReader reader = assembly.Reader;

        switch (token.Kind)
        {
            case HandleKind.FieldDefinition:
                TypeDefinitionHandle declaring = reader.GetFieldDefinition((FieldDefinitionHandle)token).GetDeclaringType();
                return new Members.TypeKey(assembly.Name, TypeNames.Of(reader, declaring));

            case HandleKind.MemberReference:
                MemberReference reference = reader.GetMemberReference((MemberReferenceHandle)token);
                return reference.GetKind() == MemberReferenceKind.Field ? Members.OwnerOf(assembly, reference.Parent) : null;

            default:
                return null;
        }
    }

    /// <summary>The written types an instance keeps in its fields.</summary>
    private static HashSet<string> FieldTypes(MetadataReader reader, TypeDefinition type, Dictionary<string, string> written)
    {
        HashSet<string> held = new HashSet<string>(StringComparer.Ordinal);

        foreach (FieldDefinitionHandle field in type.GetFields())
        {
            string fieldType = Head(DocumentationIds.FieldType(reader, field));

            if (written.ContainsKey(fieldType))
            {
                held.Add(fieldType);
            }
        }

        return held;
    }

    /// <summary>
    /// True when the act hands something back through a parameter: a <c>ref</c>, or an <c>out</c>
    /// on a method that does not return <c>bool</c> (<c>Acts.ActReturnsWhatItChanged</c>).
    /// </summary>
    private static bool ByReference(MetadataReader reader, MethodDefinition method, ImmutableArray<string> parameters, string returns)
    {
        Dictionary<int, ParameterAttributes> attributes = new Dictionary<int, ParameterAttributes>();

        foreach (ParameterHandle handle in method.GetParameters())
        {
            Parameter parameter = reader.GetParameter(handle);
            attributes[parameter.SequenceNumber] = parameter.Attributes;
        }

        bool anyOut = false;

        for (int i = 0; i < parameters.Length; i++)
        {
            if (!parameters[i].EndsWith("@", StringComparison.Ordinal))
            {
                continue;
            }

            attributes.TryGetValue(i + 1, out ParameterAttributes flags);

            if ((flags & ParameterAttributes.Out) != 0)
            {
                anyOut = true;
            }
            else if ((flags & ParameterAttributes.In) == 0)
            {
                // ref. An `in` parameter is by reference and cannot be written through.
                return true;
            }
        }

        return anyOut && returns != "System.Boolean";
    }

    /// <summary>The types <c>[assembly: ActResult]</c> names (<c>Acts.ActResultIsDeclared</c>).</summary>
    private static HashSet<string> DeclaredResults(MetadataReader reader)
    {
        HashSet<string> results = new HashSet<string>(StringComparer.Ordinal);
        ImmutableArray<string> wanted = ImmutableArray.Create(Attributes.ActResult);

        foreach (CustomAttributeHandle handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            if (Attributes.Read(reader, handle, wanted) is { } decoded
                && decoded.Value.FixedArguments.Length > 0
                && decoded.Value.FixedArguments[0].Value is string name)
            {
                // A serialized type name: cut the assembly, and write nesting the way a signature does.
                int comma = name.IndexOf(',');
                results.Add(Head((comma < 0 ? name : name.Substring(0, comma)).Replace('+', '.')));
            }
        }

        return results;
    }

    private static bool Exempt(string thrown) =>
        ExemptThrows.Contains(thrown, StringComparer.Ordinal)
        || (thrown.StartsWith("System.Argument", StringComparison.Ordinal) && thrown.EndsWith("Exception", StringComparison.Ordinal));

    /// <summary>The cross-cutting concern a call on <paramref name="type"/> is, or null (<c>Acts.ConcernsStayOutOfDomainActs</c>).</summary>
    /// <remarks>
    /// Observability is the defaults the act rules know, the logging libraries in common use, any
    /// type that is called a logger, which is how a solution's own one is found without being
    /// named, and whatever the command line adds.
    /// </remarks>
    private static string? Concern(string type, FactsOptions options)
    {
        string simple = Head(type.Substring(Math.Max(type.LastIndexOf('.'), type.LastIndexOf('+')) + 1));

        if (type.StartsWith("Microsoft.Extensions.Logging.", StringComparison.Ordinal)
            || type is "System.Diagnostics.Activity" or "System.Diagnostics.ActivitySource"
            || type.StartsWith("System.Diagnostics.Metrics.", StringComparison.Ordinal)
            || type.StartsWith("Serilog.", StringComparison.Ordinal)
            || type.StartsWith("NLog.", StringComparison.Ordinal)
            || type.StartsWith("log4net.", StringComparison.Ordinal)
            || type.StartsWith("OpenTelemetry.", StringComparison.Ordinal)
            || simple.EndsWith("Logger", StringComparison.Ordinal)
            || options.Observability.Any(prefix => type.StartsWith(prefix, StringComparison.Ordinal))
            || options.Declared.Observes.Any(prefix => Declarations.Under(type, prefix)))
        {
            return "observability";
        }

        return type.StartsWith("Polly.", StringComparison.Ordinal)
            || type.StartsWith("Microsoft.Extensions.Resilience.", StringComparison.Ordinal)
            || type.StartsWith("Microsoft.Extensions.Http.Resilience.", StringComparison.Ordinal)
            || options.Declared.Retries.Any(prefix => Declarations.Under(type, prefix))
            ? "tolerance"
            : null;
    }

    /// <summary>
    /// The bodies of the same-named method on every decorator of the act's contracts: a type that
    /// implements a contract the act's type implements, and keeps one in a field.
    /// </summary>
    private static IEnumerable<Body> Decorators(
        Members.TypeKey type,
        string method,
        Dictionary<Members.TypeKey, List<Members.TypeKey>> implemented,
        Dictionary<Members.TypeKey, List<Members.TypeKey>> implementers,
        Dictionary<Members.TypeKey, HashSet<string>> fields,
        Dictionary<ActProposal.Key, Body> bodies,
        HashSet<ActProposal.Key> notPrivate)
    {
        if (!implemented.TryGetValue(type, out List<Members.TypeKey>? contracts))
        {
            yield break;
        }

        foreach (Members.TypeKey contract in contracts)
        {
            string held = Head(contract.FullName.Replace('+', '.'));

            foreach (Members.TypeKey other in implementers[contract])
            {
                if (!other.Equals(type) && fields.TryGetValue(other, out HashSet<string>? kept) && kept.Contains(held))
                {
                    yield return Gather(new ActProposal.Key(other, method), bodies, notPrivate);
                }
            }
        }
    }

    private static void Add(Dictionary<Members.TypeKey, List<Members.TypeKey>> map, Members.TypeKey key, Members.TypeKey value)
    {
        if (!map.TryGetValue(key, out List<Members.TypeKey>? list))
        {
            map[key] = list = new List<Members.TypeKey>();
        }

        list.Add(value);
    }

    /// <summary>The namespace two namespaces share, by whole segments.</summary>
    private static string CommonNamespace(string? so, string next)
    {
        if (so is null)
        {
            return next;
        }

        string[] a = so.Split('.');
        string[] b = next.Split('.');
        int same = 0;

        while (same < a.Length && same < b.Length && a[same] == b[same])
        {
            same++;
        }

        return string.Join(".", a.Take(same));
    }

    /// <summary>
    /// The slice a namespace is in: the assembly's root namespace and the levels under it that the
    /// depth allows.
    /// </summary>
    /// <remarks>
    /// A feature is a folder under the root, and what it keeps in folders of its own is still the
    /// feature: <c>Shop.Orders.Commands</c> and <c>Shop.Orders.Queries</c> are one slice at depth 1.
    /// </remarks>
    private static string Slice(string root, string ns, int depth)
    {
        // A namespace outside the root, or an assembly whose types share none: as many levels as
        // the root has, or one, and then the depth.
        if (root.Length == 0 || !(ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal)))
        {
            int levels = (root.Length == 0 ? 1 : root.Split('.').Length) + depth;
            return string.Join(".", ns.Split('.').Take(levels));
        }

        string[] under = ns.Length == root.Length ? Array.Empty<string>() : ns.Substring(root.Length + 1).Split('.');
        return under.Length == 0 || depth == 0 ? root : root + "." + string.Join(".", under.Take(depth));
    }

    private static string Percent(double share) =>
        (share * 100).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>A type without its arguments, array marks or by-reference mark.</summary>
    private static string Head(string type)
    {
        int cut = type.IndexOfAny(new[] { '{', '[', '@', '*', '`' });
        return cut < 0 ? type : type.Substring(0, cut);
    }

    /// <summary>What a <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c> carries, or the type itself.</summary>
    private static string Unwrapped(string returns)
    {
        foreach (string wrapper in new[] { "System.Threading.Tasks.Task{", "System.Threading.Tasks.ValueTask{" })
        {
            if (returns.StartsWith(wrapper, StringComparison.Ordinal) && returns.EndsWith("}", StringComparison.Ordinal))
            {
                return returns.Substring(wrapper.Length, returns.Length - wrapper.Length - 1);
            }
        }

        return returns;
    }

    private static string Namespace(string typeName)
    {
        int dot = typeName.LastIndexOf('.');
        return dot < 0 ? string.Empty : typeName.Substring(0, dot);
    }

    private static string Short(string typeName) => typeName.Substring(typeName.LastIndexOf('.') + 1);

    private static string Display(string id)
    {
        int parameters = id.IndexOf('(');
        return (parameters < 0 ? id : id.Substring(0, parameters)).Substring(2);
    }
}
