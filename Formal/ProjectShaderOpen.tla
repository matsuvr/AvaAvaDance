------------------------- MODULE ProjectShaderOpen -------------------------
EXTENDS Naturals
Slots == {1,2}
Prior == {3,4}
VARIABLES phase, registry, materials, archives, approved, badPack, badActor, path, source, identities, attached
vars == <<phase,registry,materials,archives,approved,badPack,badActor,path,source,identities,attached>>
OldBindings == [i \in Slots |-> i+2]
NewBindings == [i \in Slots |-> i]
Inputs == <<archives,approved,badPack,badActor,source,identities>>
ValidOwners == identities[1] # identities[2] /\ 0 \notin {identities[i] : i \in Slots}
Init == /\ phase = "read" /\ registry = Prior /\ materials = OldBindings /\ path = "old"
        /\ identities \in [Slots -> 0..2] /\ source \in 0..2 /\ attached = 0
        /\ archives \in BOOLEAN /\ approved \in SUBSET Slots /\ badPack \in 0..2 /\ badActor \in 0..2
Detach == /\ phase = "read" /\ archives /\ ValidOwners /\ approved = Slots
          /\ phase' = "packs" /\ materials' = <<>> /\ attached' = 0 /\ registry' = {}
          /\ UNCHANGED <<path,Inputs>>
LoadPack(i) == /\ phase = "packs" /\ i \in Slots /\ registry = 1..(i-1) /\ badPack # i
               /\ registry' = registry \cup {i} /\ phase' = IF i = 2 THEN "actors" ELSE phase
               /\ UNCHANGED <<materials,path,Inputs,attached>>
Attach(i) == /\ phase = "actors" /\ i \notin DOMAIN materials /\ i \in registry /\ badActor # i
             /\ materials' = [j \in DOMAIN materials \cup {i} |-> j]
             /\ phase' = IF DOMAIN materials' = Slots THEN "bind" ELSE phase
             /\ UNCHANGED <<registry,path,Inputs,attached>>
Bind == /\ phase = "bind" /\ source \in DOMAIN materials /\ attached' = materials[source]
        /\ phase' = "finalize" /\ UNCHANGED <<materials,registry,path,Inputs>>
Commit == /\ phase = "finalize" /\ phase' = "opened" /\ path' = "new"
          /\ UNCHANGED <<materials,registry,Inputs,attached>>
Reject == /\ phase = "read" /\ (~archives \/ ~ValidOwners \/ approved # Slots) /\ phase' = "failed"
          /\ UNCHANGED <<materials,registry,path,Inputs,attached>>
Rollback == /\ phase \in {"packs","actors","bind","finalize"} /\ phase' = "restorePacks"
            /\ materials' = <<>> /\ attached' = 0 /\ UNCHANGED <<registry,path,Inputs>>
RestorePacks == /\ phase = "restorePacks" /\ registry' = Prior /\ phase' = "restoreScene"
                /\ UNCHANGED <<materials,path,Inputs,attached>>
RestoreScene == /\ phase = "restoreScene" /\ materials' = OldBindings /\ phase' = "failed"
                /\ UNCHANGED <<registry,path,Inputs,attached>>
Next == Detach \/ (\E i \in Slots : LoadPack(i) \/ Attach(i)) \/ Bind \/ Commit \/ Reject \/ Rollback
        \/ RestorePacks \/ RestoreScene \/ (phase \in {"opened","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
LiveBindings == \A i \in DOMAIN materials : materials[i] \in registry
NoEarlyPath == phase # "opened" => path = "old"
ValidReference == attached # 0 => DOMAIN materials = Slots /\ attached \in registry /\ attached = source
FailedOpen == phase = "failed" => attached = 0 /\ registry = Prior /\ materials = OldBindings
Opened == phase = "opened" => archives /\ ValidOwners /\ attached = source /\ source \in Slots /\ badPack = 0 /\ badActor = 0 /\ path = "new"
                              /\ registry = Slots /\ materials = NewBindings
OnlyApproved == (registry \cap Slots) \subseteq approved
CanOpen == archives /\ ValidOwners /\ approved = Slots /\ badPack = 0 /\ badActor = 0 /\ source \in Slots
OpenAvailable == CanOpen =>
    CASE phase = "read" -> ENABLED (Next /\ phase' = "packs")
      [] phase = "packs" -> ENABLED (Next /\ registry' # registry)
      [] phase = "actors" -> ENABLED (Next /\ DOMAIN materials' \ DOMAIN materials # {})
      [] phase = "bind" -> ENABLED (Next /\ phase' = "finalize")
      [] phase = "finalize" -> ENABLED (Next /\ phase' = "opened")
      [] OTHER -> TRUE
=========================================================================
