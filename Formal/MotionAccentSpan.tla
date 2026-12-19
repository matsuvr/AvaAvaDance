---- MODULE MotionAccentSpan ----
EXTENDS Naturals

Frames == 0..6
Interior == 1..5
VARIABLES barriers, marker, span, changed
vars == <<barriers, marker, span, changed>>

Init == /\ barriers \in SUBSET Frames
        /\ marker \in Frames
        /\ span = IF marker \in Interior \ barriers THEN {marker} ELSE {}
        /\ changed = {}

Neighbors(f) == {g \in Frames : f = g + 1 \/ g = f + 1}
Grow == \E f \in (Frames \ barriers) \ span :
          /\ Neighbors(f) \cap span # {}
          /\ span' = span \cup {f}
          /\ UNCHANGED <<barriers, marker, changed>>
Write == \E f \in (Interior \cap span) \ changed :
           /\ changed' = changed \cup {f}
           /\ UNCHANGED <<barriers, marker, span>>
Done == changed = (Interior \cap span) /\ ~ENABLED Grow
Spec == Init /\ [][Grow \/ Write \/ (Done /\ UNCHANGED vars)]_vars

NoCrossing == \A source, destination \in span :
                \A f \in Frames : source <= f /\ f <= destination => f \notin barriers
ProtectedMarker == marker \notin Interior \ barriers => span = {}
RangeEdges == changed \subseteq Interior /\ changed \subseteq span
CompleteSpan == ~ENABLED Grow =>
    \A f \in Frames :
        LET between == {i \in Frames : (marker <= i /\ i <= f) \/ (f <= i /\ i <= marker)}
        IN (f \in span) = (marker \in Interior /\ between \cap barriers = {})
====
