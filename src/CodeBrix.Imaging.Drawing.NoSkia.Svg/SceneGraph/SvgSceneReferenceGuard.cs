using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CodeBrix.SvgParse;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg;

// Stops reference cycles between resources whose content is compiled each time it is used
// (pattern content, marker content). A pattern whose content is painted with the same pattern,
// directly or through other patterns, markers, masks or use elements, would otherwise recurse until
// the stack overflows - which ends the process and cannot be caught. SVG treats such a reference as
// invalid: the paint falls back (or is none) and the marker is not drawn.
//
// Three independent bounds, so that a regression in one still cannot overflow the stack:
//   1. the set of resources being compiled on this thread (the cycle itself),
//   2. a nesting depth limit far below anything the stack could not hold,
//   3. the runtime's own stack-headroom check.
internal static class SvgSceneReferenceGuard
{
    internal const int MaxNestingDepth = 32;

    [ThreadStatic]
    private static HashSet<SvgElement> s_activeResources;

    [ThreadStatic]
    private static int s_nestingDepth;

    // Whether enough stack remains to compile one more level of content; false means the caller
    // must give up on that content instead of recursing further.
    internal static bool HasSufficientStack => RuntimeHelpers.TryEnsureSufficientExecutionStack();

    // Enters a resource's content. False when the resource is already being compiled on this
    // thread (a reference cycle), when the nesting limit is reached, or when the stack is low;
    // the caller then treats the reference as invalid. Every true result must be paired with Exit.
    internal static bool TryEnter(SvgElement resource)
    {
        if (resource is null || s_nestingDepth >= MaxNestingDepth || !HasSufficientStack)
        {
            return false;
        }

        s_activeResources ??= new HashSet<SvgElement>(ReferenceEqualityComparer.Instance);
        if (!s_activeResources.Add(resource))
        {
            return false;
        }

        s_nestingDepth++;
        return true;
    }

    internal static void Exit(SvgElement resource)
    {
        if (resource is not null && s_activeResources is not null && s_activeResources.Remove(resource))
        {
            s_nestingDepth--;
        }
    }
}
