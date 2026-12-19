namespace Sample.Layer1;

/// <summary>
/// Something with a name.
/// </summary>
/// <remarks>
/// The one interface in the samples, and the subject of the measured rule's sample.
/// <see cref="Service"/> calls <see cref="Name"/> and nothing calls <see cref="Describe"/>. That is
/// a fact about every assembly that can see the interface, so the analyzers do not compute it.
/// The samples job does, with
/// <c>decisiondriven-report facts</c> and passes it to the violating build, where a tolerance in
/// <c>samples/Consumer/measures/</c> makes it DD0029 at <see cref="Describe"/>. The conforming
/// build has neither the facts nor the tolerance and says nothing.
/// </remarks>
internal interface INamed
{
    /// <summary>
    /// Gets the name.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Describes the thing in a sentence.
    /// </summary>
    /// <returns>The description.</returns>
    string Describe();
}
