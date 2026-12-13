------------------------- MODULE MaterialVariants -------------------------
EXTENDS Naturals, Sequences
VARIABLES source, requested, live, candidate, staged, saved, opened, installed, translucent, fingerprint
vars == <<source, requested, live, candidate, staged, saved, opened, installed, translucent, fingerprint>>
Models == {1, 2}
Keys == {0, 1, 2}
Generations == {1, 2}
Variant(g,k) == <<g,k>>
Init == /\ source = 1 /\ requested \in [Models -> Keys]
        /\ live = [m \in Models |-> Variant(source,requested[m])]
        /\ candidate = 0 /\ staged = {}
        /\ translucent = FALSE /\ fingerprint = 0
        /\ saved = 0 /\ opened = 0 /\ installed = <<1>>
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
Save == /\ candidate = 0 /\ saved' = source /\ opened' = 0
        /\ fingerprint' = IF translucent THEN live[1][1] ELSE source
        /\ UNCHANGED <<source,requested,live,candidate,staged>>
Open == /\ candidate = 0 /\ saved # 0 /\ saved = source /\ opened' = saved
        /\ UNCHANGED <<source,requested,live,candidate,staged,saved>>
NewProject == /\ candidate = 0 /\ source' = installed[Len(installed)] /\ opened' = 0
              /\ live' = [m \in Models |-> Variant(source',requested[m])]
              /\ UNCHANGED <<requested,candidate,staged,saved,installed>>
Display == /\ candidate = 0 /\ translucent' = ~translucent
           /\ UNCHANGED <<source,requested,live,candidate,staged,saved,opened,installed,fingerprint>>
Step == NewProject \/ (Open /\ UNCHANGED installed)
        \/ (Publish /\ opened' = 0 /\ installed' = <<source,candidate>> /\ UNCHANGED saved)
        \/ (((\E m \in Models, k \in Keys : Use(m,k)) \/ (\E g \in Generations : Begin(g))
            \/ (\E k \in Keys : Compile(k)) \/ Fail) /\ UNCHANGED <<saved,opened,installed>>)
Next == Display \/ (Save /\ UNCHANGED <<installed,translucent>>)
        \/ (Step /\ UNCHANGED <<translucent,fingerprint>>)
Modified == fingerprint # source
PackIdentity == /\ (saved # 0 => (Modified <=> saved # source))
                /\ (translucent => live[1][1] = source)
ExactSource == /\ (opened # 0 => opened = source)
               /\ source = installed[Len(installed)]
Spec == Init /\ [][Next]_vars
CorrectVariant == \A m \in Models : live[m] = Variant(source,requested[m])
GenerationIsolation == staged \subseteq {Variant(candidate,k) : k \in Keys}
=========================================================================
