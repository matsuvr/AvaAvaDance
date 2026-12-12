------------------------- MODULE MaterialVariants -------------------------
EXTENDS Naturals
VARIABLES source, requested, live, candidate, staged
vars == <<source, requested, live, candidate, staged>>
Models == {1, 2}
Keys == {0, 1, 2}
Generations == {1, 2}
Variant(g,k) == <<g,k>>
Init == /\ source = 1 /\ requested \in [Models -> Keys]
        /\ live = [m \in Models |-> Variant(source,requested[m])]
        /\ candidate = 0 /\ staged = {}
Use(m,k) == /\ candidate = 0 /\ requested' = [requested EXCEPT ![m] = k]
            /\ live' = [live EXCEPT ![m] = Variant(source,k)]
            /\ UNCHANGED <<source,candidate,staged>>
Begin(g) == /\ candidate = 0 /\ g # source /\ candidate' = g
            /\ UNCHANGED <<source,requested,live,staged>>
Compile(k) == /\ candidate # 0 /\ staged' = staged \cup {Variant(candidate,k)}
              /\ UNCHANGED <<source,requested,live,candidate>>
Publish == /\ candidate # 0 /\ \A m \in Models : Variant(candidate,requested[m]) \in staged
           /\ source' = candidate /\ live' = [m \in Models |-> Variant(candidate,requested[m])]
           /\ candidate' = 0 /\ staged' = {} /\ UNCHANGED requested
Fail == /\ candidate # 0 /\ candidate' = 0 /\ staged' = {}
        /\ UNCHANGED <<source,requested,live>>
Next == (\E m \in Models, k \in Keys : Use(m,k)) \/ (\E g \in Generations : Begin(g))
        \/ (\E k \in Keys : Compile(k)) \/ Publish \/ Fail
Spec == Init /\ [][Next]_vars
CorrectVariant == \A m \in Models : live[m] = Variant(source,requested[m])
GenerationIsolation == staged \subseteq {Variant(candidate,k) : k \in Keys}
=========================================================================
