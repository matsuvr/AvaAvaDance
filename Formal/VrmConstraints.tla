-------------------------- MODULE VrmConstraints --------------------------
Actors == {1, 2}
Kinds == {"node", "spring"}
UseModel == [a \in Actors |-> FALSE]
NoConstraints == [a \in Actors |-> {}]

VARIABLES authored, present, selected, ignored, saved, applied, dirty
vars == <<authored, present, selected, ignored, saved, applied, dirty>>

Init == /\ authored \in [Actors -> SUBSET Kinds]
        /\ present = {} /\ selected = 0 /\ ignored = UseModel /\ saved = UseModel
        /\ applied = NoConstraints /\ dirty = FALSE

Select(a) == /\ a \in present /\ selected' = a
             /\ UNCHANGED <<authored, present, ignored, saved, applied, dirty>>

Toggle == /\ selected \in present /\ authored[selected] # {}
          /\ ignored' = [ignored EXCEPT ![selected] = ~@] /\ dirty' = TRUE
          /\ UNCHANGED <<authored, present, selected, saved, applied>>

Add(a) == /\ a \in Actors \ present
          /\ present' = present \cup {a} /\ selected' = a
          /\ applied' = NoConstraints /\ dirty' = TRUE
          /\ UNCHANGED <<authored, ignored, saved>>

Remove(a) == /\ a \in present /\ present' = present \ {a}
             /\ selected' = IF selected = a THEN 0 ELSE selected
             /\ ignored' = [ignored EXCEPT ![a] = FALSE]
             /\ applied' = NoConstraints /\ dirty' = TRUE
             /\ UNCHANGED <<authored, saved>>

Save == /\ present = Actors /\ saved' = ignored
        /\ UNCHANGED <<authored, present, selected, ignored, applied, dirty>>

Open == /\ present' = Actors /\ selected' = 1
        /\ ignored' = saved /\ applied' = NoConstraints /\ dirty' = TRUE
        /\ UNCHANGED <<authored, saved>>

Rollback == /\ applied' = NoConstraints /\ dirty' = TRUE
            /\ UNCHANGED <<authored, present, selected, ignored, saved>>

Sync == /\ dirty
        /\ applied' = [a \in Actors |-> IF a \in present /\ ~ignored[a] THEN authored[a] ELSE {}]
        /\ dirty' = FALSE /\ UNCHANGED <<authored, present, selected, ignored, saved>>

Next == Toggle \/ Save \/ Open \/ Rollback \/ Sync
        \/ (\E a \in Actors : Select(a) \/ Add(a) \/ Remove(a))
Spec == Init /\ [][Next]_vars /\ WF_vars(Sync)

TypeOK == /\ authored \in [Actors -> SUBSET Kinds]
          /\ present \subseteq Actors /\ selected \in Actors \cup {0}
          /\ ignored \in [Actors -> BOOLEAN] /\ saved \in [Actors -> BOOLEAN]
          /\ applied \in [Actors -> SUBSET Kinds] /\ dirty \in BOOLEAN
SelectionIsPresent == selected = 0 \/ selected \in present
ModeRequiresConstraints == \A a \in Actors : ignored[a] => (a \in present /\ authored[a] # {})
OnlyAuthored == \A a \in Actors : applied[a] \subseteq authored[a]
AppliedAfterSync == ~dirty => \A a \in Actors : \A kind \in Kinds :
    kind \in applied[a] <=> (a \in present /\ ~ignored[a] /\ kind \in authored[a])
ModesAreIsolated == [][Toggle => \A a \in Actors \ {selected} : ignored'[a] = ignored[a]]_vars
SnapshotsAreIsolated == [][(~Save => saved' = saved) /\ authored' = authored]_vars
ReopenRestoresSnapshot == [][Open => ignored' = saved]_vars
EventuallySynced == dirty ~> ~dirty
===========================================================================
