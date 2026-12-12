using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;

namespace Unity.U2D.Physics.Editor
{
    // The ordering and click-cycling rules for scene-view layer picking, kept free of any editor or engine state so they can be tested directly.
    // A pick query returns the layers under the cursor in broadphase order, which is arbitrary; Sort puts them in the stable order the cycle walks.
    internal static class PhysicsAreaPickSelection
    {
        // One pickable layer under the cursor: the area it belongs to, that area's position in the tool's target order, the layer index within it,
        // and the squared distance from the click to the nearest of its pick shapes.
        internal struct Candidate
        {
            public PhysicsArea area;
            public int areaOrder;
            public int layerIndex;
            public float distanceSqr;
        }

        // Sort candidates into the stable cycle order: nearest to the click first, then by the area's target order, then by layer index within the area.
        // Distance discriminates where outlines stack (a contour group's rings all under one click pick the outline actually aimed at).
        // A solid pick shape containing the click measures zero, so overlapping fills tie and keep the target/layer order.
        internal static void Sort(List<Candidate> candidates) => candidates.Sort(CandidateComparison);

        // The index of the candidate a Single-mode click selects, given the candidate that is currently selected (the cycle's seed).
        // The nearest candidate wins outright; cycling only happens among candidates at the same distance as the nearest (truly stacked shapes, e.g. overlapping solid fills).
        // A lone nearest (a contour outline) is simply re-selected, so repeated clicks never wander off to farther candidates.
        // When the seed is absent (nothing selected, or a candidate set that changed underneath), the nearest wins.
        // Returns -1 only for an empty list.
        internal static int WinnerIndex(List<Candidate> candidates, PhysicsArea selectedArea, int selectedLayerIndex)
        {
            if (candidates.Count == 0)
                return -1;

            // The list is sorted by distance, so everything tying the nearest forms a prefix.
            var nearestDistance = candidates[0].distanceSqr;

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!ReferenceEquals(candidate.area, selectedArea) || candidate.layerIndex != selectedLayerIndex)
                    continue;

                // The selected candidate is farther than the nearest, so it is not what this click aims at: the nearest wins.
                if (candidate.distanceSqr != nearestDistance)
                    break;

                // The selected candidate ties the nearest: advance through the equal-distance prefix, wrapping to its start.
                var next = i + 1;
                return next < candidates.Count && candidates[next].distanceSqr == nearestDistance ? next : 0;
            }

            return 0;
        }

        #region Internal

        // Comparison delegate for Sort, kept as a field so sorting never allocates a fresh delegate.
        // NoAutoStaticsCleanup: a readonly immutable delegate over no state, so it never needs resetting and cannot be reassigned.
        [NoAutoStaticsCleanup] private static readonly Comparison<Candidate> CandidateComparison = (a, b) =>
            a.distanceSqr != b.distanceSqr ? a.distanceSqr.CompareTo(b.distanceSqr) :
            a.areaOrder != b.areaOrder ? a.areaOrder.CompareTo(b.areaOrder) : a.layerIndex.CompareTo(b.layerIndex);

        #endregion
    }
}
