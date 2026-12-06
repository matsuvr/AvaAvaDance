-------------------------- MODULE VrmConstraints --------------------------
Actors == {1, 2}
Kinds == {"node", "spring"}
NoConstraints == [a \in Actors |-> {}]
LegacyModes(authored, disabled) == [a \in Actors |-> IF a \in disabled THEN authored[a] ELSE {}]

VARIABLES authored, present, selected, ignored, saved, applied, dirty
vars == <<authored, present, selected, ignored, saved, applied, dirty>>

Init == /\ authored \in [Actors -> SUBSET Kinds]
        /\ present = {} /\ selected = 0 /\ ignored = NoConstraints
        /\ \E disabled \in SUBSET Actors : saved = LegacyModes(authored, disabled)
        /\ applied = NoConstraints /\ dirty = FALSE

Select(a) == /\ a \in present /\ selected' = a
             /\ UNCHANGED <<authored, present, ignored, saved, applied, dirty>>

Toggle(a, kind) == /\ a \in present /\ kind \in authored[a]
                   /\ ignored' = [ignored EXCEPT ![a] = IF kind \in @ THEN @ \ {kind} ELSE @ \cup {kind}]
                   /\ dirty' = TRUE
                   /\ UNCHANGED <<authored, present, selected, saved, applied>>

Add(a) == /\ a \in Actors \ present
          /\ present' = present \cup {a} /\ selected' = a
          /\ applied' = NoConstraints /\ dirty' = TRUE
          /\ UNCHANGED <<authored, ignored, saved>>

Remove(a) == /\ a \in present /\ present' = present \ {a}
             /\ selected' = IF selected = a THEN 0 ELSE selected
             /\ ignored' = [ignored EXCEPT ![a] = {}]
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
        /\ applied' = [a \in Actors |-> IF a \in present THEN authored[a] \ ignored[a] ELSE {}]
        /\ dirty' = FALSE /\ UNCHANGED <<authored, present, selected, ignored, saved>>

Next == Save \/ Open \/ Rollback \/ Sync
        \/ (\E a \in Actors : Select(a) \/ Add(a) \/ Remove(a) \/ (\E kind \in Kinds : Toggle(a, kind)))
Spec == Init /\ [][Next]_vars /\ WF_vars(Sync)

TypeOK == /\ authored \in [Actors -> SUBSET Kinds]
          /\ present \subseteq Actors /\ selected \in Actors \cup {0}
          /\ ignored \in [Actors -> SUBSET Kinds] /\ saved \in [Actors -> SUBSET Kinds]
          /\ applied \in [Actors -> SUBSET Kinds] /\ dirty \in BOOLEAN
SelectionIsPresent == selected = 0 \/ selected \in present
ModeRequiresConstraints == \A a \in Actors : ignored[a] \subseteq authored[a] /\ (a \notin present => ignored[a] = {})
OnlyAuthored == \A a \in Actors : applied[a] \subseteq authored[a]
AppliedAfterSync == ~dirty => \A a \in Actors : \A kind \in Kinds :
    kind \in applied[a] <=> (a \in present /\ kind \notin ignored[a] /\ kind \in authored[a])
ModesAreIsolated == [][\A a \in Actors, kind \in Kinds : Toggle(a, kind) =>
    /\ selected' = selected
    /\ ignored'[a] \ {kind} = ignored[a] \ {kind}
    /\ \A b \in Actors \ {a} : ignored'[b] = ignored[b]]_vars
SnapshotsAreIsolated == [][(~Save => saved' = saved) /\ authored' = authored]_vars
ReopenRestoresSnapshot == [][Open => ignored' = saved]_vars
EventuallySynced == dirty ~> ~dirty
===========================================================================
