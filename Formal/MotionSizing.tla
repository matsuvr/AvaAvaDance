-------------------------- MODULE MotionSizing --------------------------
EXTENDS Integers
VARIABLES phase, file, source, target, captured, before, current
vars == <<phase, file, source, target, captured, before, current>>
Values == {0, 1}
Init == /\ phase = "edit" /\ file = -1 /\ source \in Values /\ target \in Values
        /\ captured = -1 /\ before = -1 /\ current = TRUE

SelectFile == /\ phase = "edit" /\ file' \in Values
              /\ UNCHANGED <<phase, source, target, captured, before, current>>
UseLive == /\ phase = "edit" /\ file' = -1
           /\ UNCHANGED <<phase, source, target, captured, before, current>>
EditSource == /\ phase = "edit" /\ source' = 1 - source
              /\ UNCHANGED <<phase, file, target, captured, before, current>>
Start == /\ phase = "edit" /\ phase' = "running"
         /\ captured' = IF file = -1 THEN source ELSE file
         /\ before' = target /\ current' = TRUE /\ UNCHANGED <<file, source, target>>
Invalidate == /\ phase = "running" /\ current' = FALSE
              /\ source' \in Values /\ target' \in Values
              /\ UNCHANGED <<phase, file, captured, before>>
Discard == /\ phase = "running" /\ phase' = "edit"
           /\ UNCHANGED <<file, source, target, captured, before, current>>
Apply == /\ phase = "running" /\ current /\ phase' = "applied"
         /\ target' = captured /\ UNCHANGED <<file, source, captured, before, current>>
Undo == /\ phase = "applied" /\ phase' = "undone" /\ target' = before
        /\ UNCHANGED <<file, source, captured, before, current>>
Redo == /\ phase = "undone" /\ phase' = "applied" /\ target' = captured
        /\ UNCHANGED <<file, source, captured, before, current>>
Next == SelectFile \/ UseLive \/ EditSource \/ Start \/ Invalidate \/ Discard \/ Apply \/ Undo \/ Redo
Spec == Init /\ [][Next]_vars
AppliedInput == phase = "applied" => current /\ target = (IF file = -1 THEN source ELSE file)
Restored == phase = "undone" => target = before
NoPartialResult == [][((SelectFile \/ UseLive \/ Start \/ Discard) => UNCHANGED <<source, target>>)]_vars
ReadOnlyInput == [][((Apply \/ Undo \/ Redo) => UNCHANGED <<file, source>>)]_vars
=========================================================================
