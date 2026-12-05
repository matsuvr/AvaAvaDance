------------------------- MODULE ProjectShaderOpen -------------------------
EXTENDS Naturals
Slots == {1,2}
Prior == {3,4}
VARIABLES phase, registry, materials, archives, approved, badPack, badActor, path
vars == <<phase,registry,materials,archives,approved,badPack,badActor,path>>
OldBindings == [i \in Slots |-> i+2]
NewBindings == [i \in Slots |-> i]
Inputs == <<archives,approved,badPack,badActor>>
Init == /\ phase = "read" /\ registry = Prior /\ materials = OldBindings /\ path = "old"
        /\ archives \in BOOLEAN /\ approved \in SUBSET Slots /\ badPack \in 0..2 /\ badActor \in 0..2
Detach == /\ phase = "read" /\ archives /\ approved = Slots
          /\ phase' = "packs" /\ materials' = <<>> /\ registry' = {}
          /\ UNCHANGED <<path,Inputs>>
LoadPack(i) == /\ phase = "packs" /\ i \in Slots /\ registry = 1..(i-1) /\ badPack # i
               /\ registry' = registry \cup {i} /\ phase' = IF i = 2 THEN "actors" ELSE phase
               /\ UNCHANGED <<materials,path,Inputs>>
Attach(i) == /\ phase = "actors" /\ DOMAIN materials = 1..(i-1) /\ i \in registry /\ badActor # i
             /\ materials' = [j \in 1..i |-> IF j = i THEN i ELSE materials[j]]
             /\ phase' = IF i = 2 THEN "finalize" ELSE phase
             /\ UNCHANGED <<registry,path,Inputs>>
Commit == /\ phase = "finalize" /\ phase' = "opened" /\ path' = "new"
          /\ UNCHANGED <<materials,registry,Inputs>>
Reject == /\ phase = "read" /\ (~archives \/ approved # Slots) /\ phase' = "failed"
          /\ UNCHANGED <<materials,registry,path,Inputs>>
Rollback == /\ phase \in {"packs","actors","finalize"} /\ phase' = "restorePacks"
            /\ materials' = <<>> /\ UNCHANGED <<registry,path,Inputs>>
RestorePacks == /\ phase = "restorePacks" /\ registry' = Prior /\ phase' = "restoreScene"
                /\ UNCHANGED <<materials,path,Inputs>>
RestoreScene == /\ phase = "restoreScene" /\ materials' = OldBindings /\ phase' = "failed"
                /\ UNCHANGED <<registry,path,Inputs>>
Next == Detach \/ (\E i \in Slots : LoadPack(i) \/ Attach(i)) \/ Commit \/ Reject \/ Rollback
        \/ RestorePacks \/ RestoreScene \/ (phase \in {"opened","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
LiveBindings == \A i \in DOMAIN materials : materials[i] \in registry
NoEarlyPath == phase # "opened" => path = "old"
FailedOpen == phase = "failed" => registry = Prior /\ materials = OldBindings
Opened == phase = "opened" => archives /\ badPack = 0 /\ badActor = 0 /\ path = "new"
                              /\ registry = Slots /\ materials = NewBindings
OnlyApproved == (registry \cap Slots) \subseteq approved
=========================================================================
