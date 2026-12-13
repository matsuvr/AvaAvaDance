---------------------------- MODULE SceneLook ----------------------------
EXTENDS Integers

Slots == {"hair", "face"}
Lights == {"key", "fill"}
Natural == [slot \in Slots |-> 0]
Assignments == [Slots -> 0..3]
Imported == 1
Shared == 3
Base == 0
ChangeSurface(values, targets, material) == [s \in Slots |-> IF s \in targets THEN material ELSE values[s]]
VARIABLES subject, available, looks, archived, history, solo, powered, rendering, lamps, screen
vars == <<subject, available, looks, archived, history, solo, powered, rendering, lamps, screen>>
Visible(power, one, output) == IF output \/ one = "all" THEN power ELSE power \cap {one}
Resolve(next) == [s \in Slots |-> IF ~available /\ next[s] = Imported THEN Base ELSE next[s]]
Init == /\ available = TRUE
        /\ subject \in {"materials","lights"}
        /\ looks = Natural /\ archived = Natural /\ history = Natural
        /\ solo = "all" /\ powered = Lights /\ rendering = FALSE
        /\ lamps = Lights /\ screen = Natural
Edit(targets, value) == /\ (value # Imported \/ available)
                     /\ ~rendering /\ subject = "materials"
                     /\ history' = looks /\ looks' = ChangeSurface(looks, targets, value)
                     /\ screen' = ChangeSurface(screen, targets, value)
                     /\ UNCHANGED <<archived, solo, powered, rendering, lamps>>
UndoRedo == /\ ~rendering /\ subject = "materials"
            /\ looks' = Resolve(history) /\ screen' = Resolve(history) /\ history' = looks
            /\ UNCHANGED <<archived, solo, powered, rendering, lamps>>
Save == /\ ~rendering /\ archived' = looks /\ UNCHANGED <<looks,history,solo,powered,rendering,lamps,screen>>
Open == /\ ~rendering /\ looks' = Resolve(archived) /\ history' = Resolve(archived) /\ screen' = Resolve(archived)
        /\ solo' = "all" /\ lamps' = powered /\ UNCHANGED <<archived,powered,rendering>>
ChangeLighting(p, s) == /\ ~rendering /\ subject = "lights" /\ powered' = p /\ solo' = s
                        /\ lamps' = Visible(p,s,FALSE) /\ UNCHANGED <<looks,archived,history,rendering,screen>>
Render == /\ rendering' = ~rendering /\ lamps' = Visible(powered,solo,~rendering)
          /\ screen' = looks /\ UNCHANGED <<looks,archived,history,solo,powered>>
EditShared == /\ subject = "materials" /\ ~rendering
              /\ \E old \in {2, Shared} : Edit({s \in Slots : looks[s] = old}, IF old = Shared THEN 2 ELSE Shared)
Reject == /\ subject = "materials" /\ ~rendering /\ UNCHANGED vars
RemoveSource == /\ available /\ subject = "materials" /\ ~rendering /\ available' = FALSE
                /\ looks' = ChangeSurface(looks, {s \in Slots : looks[s] = Imported}, Base)
                /\ screen' = looks' /\ UNCHANGED <<subject, archived, history, solo, powered, rendering, lamps>>
Step == /\ UNCHANGED available
        /\ UNCHANGED subject
        /\ \/ \E targets \in SUBSET Slots, value \in Base..Shared : Edit(targets,value)
           \/ EditShared \/ Reject
           \/ UndoRedo \/ Save \/ Open \/ Render
           \/ \E s \in Lights \cup {"all"} : ChangeLighting(powered,s)
           \/ \E lamp \in Lights : ChangeLighting(IF lamp \in powered THEN powered \ {lamp} ELSE powered \cup {lamp},solo)
Next == Step \/ RemoveSource
Spec == Init /\ [][Next]_vars
NoDeletedSource == ~available => \A slot \in Slots : screen[slot] # Imported
OnlyEditedSlots == screen = looks /\ looks \in Assignments /\ archived \in Assignments /\ history \in Assignments
RestoredAssignments == [][Open => screen' = Resolve(archived)]_vars
IsolatedEdit == [][(\A slot \in Slots, material \in Base..Shared :
                    Edit({slot}, material) => \A s \in Slots \ {slot} : screen'[s] = screen[s])]_vars
OutputUsesAllEnabledLights == rendering => lamps = powered
PreviewUsesSolo == ~rendering => lamps = Visible(powered,solo,FALSE)
=============================================================================
