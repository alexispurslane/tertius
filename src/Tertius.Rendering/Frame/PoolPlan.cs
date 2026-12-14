using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The sets that a descriptor pool serves: each set layout once, with its descriptors of each type and the most sets of
/// it that the pool gives. The pool's size of each descriptor type and its <c>maxSets</c> are sums over the plan, so a
/// binding added to a layout grows the pool with no other edit (issue #117).
/// </summary>
internal sealed class PoolPlan
{
    private readonly Dictionary<ulong, (Dictionary<DescriptorType, uint> Descriptors, uint Sets)> places = [];

    /// <summary>The descriptors of each type in a set of <paramref name="bindings"/>, as a pool counts them.</summary>
    public static Dictionary<DescriptorType, uint> DescriptorsOf(ReadOnlySpan<DescriptorSetLayoutBinding> bindings)
    {
        Dictionary<DescriptorType, uint> descriptors = [];
        foreach (DescriptorSetLayoutBinding binding in bindings)
            descriptors[binding.DescriptorType] =
                descriptors.GetValueOrDefault(binding.DescriptorType) + binding.DescriptorCount;
        return descriptors;
    }

    /// <summary>
    /// Gives the pool room for <paramref name="sets"/> sets of <paramref name="layout"/>, each of which takes
    /// <paramref name="descriptors"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The plan has <paramref name="layout"/> already.</exception>
    public void Add(DescriptorSetLayout layout, IReadOnlyDictionary<DescriptorType, uint> descriptors, uint sets)
    {
        if (!places.TryAdd(layout.Handle, ([with(descriptors)], sets)))
            throw new ArgumentException($"The plan has the set layout {layout.Handle} already.", nameof(layout));
    }

    /// <summary>Whether the plan has a place for sets of <paramref name="layout"/>.</summary>
    public bool Holds(DescriptorSetLayout layout) => places.ContainsKey(layout.Handle);

    /// <summary>The most sets of <paramref name="layout"/> that the pool gives: 0 for a layout outside the plan.</summary>
    public uint SetsOf(DescriptorSetLayout layout) =>
        places.TryGetValue(layout.Handle, out (Dictionary<DescriptorType, uint> Descriptors, uint Sets) place)
            ? place.Sets
            : 0;

    /// <summary>The pool's <c>maxSets</c>: the sets of every layout.</summary>
    public uint MaxSets
    {
        get
        {
            uint sets = 0;
            foreach ((_, uint count) in places.Values)
                sets = checked(sets + count);
            return sets;
        }
    }

    /// <summary>
    /// The pool's size of each descriptor type: what each set of each layout takes, times its sets. A type that no set
    /// takes has no size.
    /// </summary>
    public DescriptorPoolSize[] Sizes()
    {
        Dictionary<DescriptorType, uint> sizes = [];
        foreach ((Dictionary<DescriptorType, uint> descriptors, uint sets) in places.Values)
        foreach ((DescriptorType type, uint count) in descriptors)
            sizes[type] = checked(sizes.GetValueOrDefault(type) + count * sets);
        return
        [
            .. sizes
                .Where(size => size.Value > 0)
                .OrderBy(size => size.Key)
                .Select(size => new DescriptorPoolSize(size.Key, size.Value)),
        ];
    }
}
