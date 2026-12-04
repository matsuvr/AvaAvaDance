---- MODULE FootPlant ----
EXTENDS Integers, TLC

Feet == {"L", "R"}
Range == 1..3
Frames == 0..4
VARIABLES phase, current, contacts, layer, enabled, previous
vars == <<phase, current, contacts, layer, enabled, previous>>
Targets == Feet \X Range
All == Feet \X Frames
Init == /\ phase = "idle" /\ current = TRUE /\ contacts = {} /\ layer = {}
        /\ previous \in {{}, {<<"L", 1>>, <<"R", 4>>}}
        /\ enabled = previous
Start == /\ phase = "idle" /\ phase' = "sampling" /\ current' = TRUE
         /\ UNCHANGED <<contacts, layer, enabled, previous>>
Observe == /\ phase = "sampling" /\ \E target \in Targets : contacts' = contacts \cup {target}
           /\ UNCHANGED <<phase, current, layer, enabled, previous>>
Invalidate == /\ phase = "sampling" /\ current /\ current' = FALSE
              /\ UNCHANGED <<phase, contacts, layer, enabled, previous>>
Cancel == /\ phase = "sampling" /\ phase' = "idle" /\ contacts' = {}
          /\ UNCHANGED <<current, layer, enabled, previous>>
Commit == /\ phase = "sampling" /\ current /\ contacts # {} /\ phase' = "applied"
          /\ layer' = contacts /\ enabled' = previous \cup contacts
          /\ UNCHANGED <<current, contacts, previous>>
Undo == /\ phase = "applied" /\ phase' = "undone" /\ layer' = {} /\ enabled' = previous
        /\ UNCHANGED <<current, contacts, previous>>
Redo == /\ phase = "undone" /\ phase' = "applied" /\ layer' = contacts /\ enabled' = previous \cup contacts
        /\ UNCHANGED <<current, contacts, previous>>
Spec == Init /\ [][Start \/ Observe \/ Invalidate \/ Cancel \/ Commit \/ Undo \/ Redo]_vars
Scope == /\ enabled \subseteq All /\ layer \subseteq Targets /\ (enabled \ Targets) = (previous \ Targets)
         /\ (phase = "applied" => current /\ layer = contacts /\ enabled = previous \cup layer)
         /\ (phase # "applied" => layer = {} /\ enabled = previous)
Bit(b) == IF b THEN 1 ELSE 0
Replay == IF phase = "idle" /\ current /\ previous = {} THEN
    \A length \in {0,1,2}, planted \in {0,1}, h \in {-1,54,55,56,95,96,110,190},
       v \in {-801,-450,0,450,451,800,801}, speed \in {0,850,851,1300,1301} :
        LET accept == /\ length > 0
                      /\ h <= length * (IF planted = 1 THEN 95 ELSE 55)
                      /\ v <= length * (IF planted = 1 THEN 800 ELSE 450)
                      /\ -v <= length * (IF planted = 1 THEN 800 ELSE 450)
                      /\ speed <= length * (IF planted = 1 THEN 1300 ELSE 850)
        IN PrintT(<<"footContact", h, v, speed, length, planted, Bit(accept)>>)
    ELSE TRUE
====
