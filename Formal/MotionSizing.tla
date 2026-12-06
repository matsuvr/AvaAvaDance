-------------------------- MODULE MotionSizing --------------------------
EXTENDS Integers
VARIABLES phase, file, source, layer, evaluated, target, captured, before, current
vars == <<phase, file, source, layer, evaluated, target, captured, before, current>>
Values == {0, 1}
Input == IF file # -1 THEN file ELSE IF evaluated THEN (source + layer) % 2 ELSE source
Init == /\ phase = "edit" /\ file = -1 /\ source \in Values /\ target \in Values
        /\ layer \in Values /\ evaluated \in BOOLEAN
        /\ captured = -1 /\ before = -1 /\ current = TRUE

SelectFile == /\ phase = "edit" /\ file' \in Values
              /\ UNCHANGED <<phase, source, layer, evaluated, target, captured, before, current>>
UseLive == /\ phase = "edit" /\ file' = -1
           /\ UNCHANGED <<phase, source, layer, evaluated, target, captured, before, current>>
EditSource == /\ phase = "edit" /\ source' = 1 - source
              /\ UNCHANGED <<phase, file, layer, evaluated, target, captured, before, current>>
EditLayer == /\ phase \in {"edit", "running"} /\ layer' = 1 - layer
             /\ current' = (current /\ phase = "edit")
             /\ UNCHANGED <<phase, file, source, evaluated, target, captured, before>>
Start == /\ phase = "edit" /\ phase' = "running"
         /\ captured' = Input
         /\ before' = target /\ current' = TRUE /\ UNCHANGED <<file, source, layer, evaluated, target>>
Invalidate == /\ phase = "running" /\ current' = FALSE
              /\ source' \in Values /\ target' \in Values
              /\ UNCHANGED <<phase, file, layer, evaluated, captured, before>>
Discard == /\ phase = "running" /\ phase' = "edit"
           /\ UNCHANGED <<file, source, layer, evaluated, target, captured, before, current>>
Apply == /\ phase = "running" /\ current /\ phase' = "applied"
         /\ target' = captured /\ UNCHANGED <<file, source, layer, evaluated, captured, before, current>>
Undo == /\ phase = "applied" /\ phase' = "undone" /\ target' = before
        /\ UNCHANGED <<file, source, layer, evaluated, captured, before, current>>
Redo == /\ phase = "undone" /\ phase' = "applied" /\ target' = captured
        /\ UNCHANGED <<file, source, layer, evaluated, captured, before, current>>
Next == SelectFile \/ UseLive \/ EditSource \/ EditLayer \/ Start \/ Invalidate \/ Discard \/ Apply \/ Undo \/ Redo
Spec == Init /\ [][Next]_vars
AppliedInput == phase = "applied" => current /\ target = Input
Restored == phase = "undone" => target = before
NoPartialResult == [][((SelectFile \/ UseLive \/ Start \/ Discard) => UNCHANGED <<source, target>>)]_vars
ReadOnlyInput == [][((Apply \/ Undo \/ Redo) => UNCHANGED <<file, source, layer, evaluated>>)]_vars
=========================================================================
