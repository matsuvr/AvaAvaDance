------------------------- MODULE SceneObjectNames -------------------------
EXTENDS Naturals
VARIABLES names, previous, after, state, selected, linked
vars == <<names, previous, after, state, selected, linked>>
Camera == 5
Labels == {1, 2, Camera}
Unique(label, other) == IF other = label \/ label = Camera THEN label + 2 ELSE label
Init == /\ names = <<1, 0>> /\ previous = 0 /\ after = 0 /\ state = "empty"
        /\ selected = 1 /\ linked = 1
Rename(label) ==
    /\ label \in Labels /\ label # Camera /\ label # names[1] /\ label # names[2]
    /\ names' = [names EXCEPT ![1] = label]
    /\ previous' = names[1] /\ after' = label /\ state' = "applied"
    /\ UNCHANGED <<selected, linked>>
Import(label) ==
    /\ names[2] = 0 /\ label \in Labels
    /\ names' = [names EXCEPT ![2] = Unique(label, names[1])]
    /\ UNCHANGED <<previous, after, state, selected, linked>>
Replay(undo) ==
    /\ state = (IF undo THEN "applied" ELSE "undone")
    /\ LET label == IF undo THEN previous ELSE after IN
        names' = [names EXCEPT ![1] = Unique(label, names[2])]
    /\ state' = IF undo THEN "undone" ELSE "applied"
    /\ UNCHANGED <<previous, after, selected, linked>>
Select == /\ names[2] # 0 /\ selected' = 3 - selected
          /\ UNCHANGED <<names, previous, after, state, linked>>
Next == (\E label \in Labels : Rename(label) \/ Import(label)) \/ Replay(TRUE) \/ Replay(FALSE) \/ Select
Spec == Init /\ [][Next]_vars
Distinct == names[1] # names[2] /\ names[1] # Camera /\ names[2] # Camera
Identity == /\ linked = 1 /\ (selected = 1 \/ (selected = 2 /\ names[2] # 0))
PreservesOther == [][((\E label \in Labels : Rename(label)) \/ Replay(TRUE) \/ Replay(FALSE)) =>
    /\ names'[2] = names[2] /\ selected' = selected /\ linked' = linked]_vars
==========================================================================
