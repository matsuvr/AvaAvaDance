---------------------------- MODULE SceneLook ----------------------------
EXTENDS Integers

Slots == {"hair", "face"}
Lights == {"key", "fill"}
Natural == [slot \in Slots |-> 0]
VARIABLES subject, looks, archived, history, solo, powered, rendering, lamps, screen
vars == <<subject, looks, archived, history, solo, powered, rendering, lamps, screen>>
Visible(power, one, output) == IF output \/ one = "all" THEN power ELSE power \cap {one}
Init == /\ subject \in {"materials","lights"}
        /\ looks = Natural /\ archived = Natural /\ history = Natural
        /\ solo = "all" /\ powered = Lights /\ rendering = FALSE
        /\ lamps = Lights /\ screen = Natural
Edit(slot, value) == /\ ~rendering /\ subject = "materials"
                     /\ history' = looks /\ looks' = [looks EXCEPT ![slot] = value]
                     /\ screen' = [screen EXCEPT ![slot] = value]
                     /\ UNCHANGED <<archived, solo, powered, rendering, lamps>>
UndoRedo == /\ ~rendering /\ subject = "materials"
            /\ looks' = history /\ screen' = history /\ history' = looks
            /\ UNCHANGED <<archived, solo, powered, rendering, lamps>>
Save == /\ ~rendering /\ archived' = looks /\ UNCHANGED <<looks,history,solo,powered,rendering,lamps,screen>>
Open == /\ ~rendering /\ looks' = archived /\ history' = archived /\ screen' = archived
        /\ solo' = "all" /\ lamps' = powered /\ UNCHANGED <<archived,powered,rendering>>
ChangeLighting(p, s) == /\ ~rendering /\ subject = "lights" /\ powered' = p /\ solo' = s
                        /\ lamps' = Visible(p,s,FALSE) /\ UNCHANGED <<looks,archived,history,rendering,screen>>
Render == /\ rendering' = ~rendering /\ lamps' = Visible(powered,solo,~rendering)
          /\ screen' = looks /\ UNCHANGED <<looks,archived,history,solo,powered>>
Next == /\ UNCHANGED subject
        /\ \/ \E slot \in Slots, value \in 0..2 : Edit(slot,value)
           \/ UndoRedo \/ Save \/ Open \/ Render
           \/ \E s \in Lights \cup {"all"} : ChangeLighting(powered,s)
           \/ \E lamp \in Lights : ChangeLighting(IF lamp \in powered THEN powered \ {lamp} ELSE powered \cup {lamp},solo)
Spec == Init /\ [][Next]_vars
OnlyEditedSlots == screen = looks
OutputUsesAllEnabledLights == rendering => lamps = powered
PreviewUsesSolo == ~rendering => lamps = Visible(powered,solo,FALSE)
=============================================================================
