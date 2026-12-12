---- MODULE CompositionRetiming ----
EXTENDS Integers

Frames == 0..2
Slots == {"motion", "composition"} \X Frames
Origin == <<"motion", 0>>
VARIABLES original, selected, delta, current, phase
vars == <<original, selected, delta, current, phase>>
Dest(s) == <<s[1], s[2] + delta>>
Targets == {Dest(s) : s \in selected}
Movable == Targets \subseteq Slots /\ Origin \notin (selected \cup Targets)
Init == /\ \E keys \in SUBSET Slots :
               /\ Origin \in keys /\ selected \in SUBSET keys /\ selected # {}
               /\ original = [s \in Slots |-> IF s \in keys THEN s[2] + 1 ELSE 0]
        /\ current = original /\ delta \in {-1, 1} /\ phase = "drag"
Moved == [s \in Slots |-> IF s \in Targets THEN original[<<s[1], s[2] - delta>>]
                          ELSE IF s \in selected THEN 0 ELSE original[s]]
Drop == /\ phase = "drag"
        /\ phase' = IF Movable THEN "applied" ELSE "rejected"
        /\ current' = IF Movable THEN Moved ELSE current
Undo == /\ phase = "applied" /\ phase' = "undone" /\ current' = original
Redo == /\ phase = "undone" /\ phase' = "applied" /\ current' = Moved
Next == /\ UNCHANGED <<original, selected, delta>>
        /\ (Drop \/ Undo \/ Redo \/ (phase = "rejected" /\ UNCHANGED <<current, phase>>))
Spec == Init /\ [][Next]_vars
AnchorPreserved == current[Origin] = original[Origin]
AtomicRejectOrUndo == phase # "applied" => current = original
MovedTogether == phase = "applied" =>
    /\ \A s \in selected : current[Dest(s)] = original[s]
    /\ \A s \in selected \ Targets : current[s] = 0
    /\ \A s \in Slots \ (selected \cup Targets) : current[s] = original[s]
====
