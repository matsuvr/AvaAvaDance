--------------------------- MODULE VpmInstall ---------------------------
EXTENDS Naturals, FiniteSets
VARIABLES required, candidate, phase, offered, chosen, installed, previous, before, material, approved, cache
vars == <<required, candidate, phase, offered, chosen, installed, previous, before, material, approved, cache>>
Versions == {1, 2, 3}
Compatible == {1, 2}
Shaders == {"authored", "assigned"}
Init == /\ required \in SUBSET Shaders /\ candidate = {}
        /\ phase = "idle" /\ offered = {} /\ chosen = 0
        /\ approved = 0 /\ cache = {}
        /\ installed = 0 /\ previous = 0 /\ before = 0 /\ material = 0
Drop == /\ phase = "idle" /\ phase' = "config"
        /\ approved' = 0 /\ UNCHANGED cache
        /\ before' = installed /\ chosen' = 0 /\ offered' = {}
        /\ UNCHANGED <<installed,previous,material>>
ReadIndex == /\ phase = "config" /\ phase' = "index"
             /\ UNCHANGED <<approved,cache>>
             /\ offered' \in SUBSET Versions
             /\ UNCHANGED <<chosen,installed,previous,before,material>>
Select == /\ phase = "index" /\ offered \cap Compatible # {}
          /\ chosen' \in offered \cap Compatible
          /\ \A v \in offered \cap Compatible : v <= chosen'
          /\ phase' = IF before # 0 /\ chosen' # before THEN "confirm" ELSE "fetch"
          /\ UNCHANGED <<offered,installed,previous,before,material,approved,cache>>
Confirm == /\ phase = "confirm" /\ approved' = chosen /\ phase' = "fetch"
           /\ UNCHANGED <<offered,chosen,installed,previous,before,material,cache>>
Fetch == /\ phase = "fetch" /\ phase' = "download"
         /\ UNCHANGED <<offered,chosen,installed,previous,before,material,approved,cache>>
Reuse == /\ phase = "fetch" /\ chosen \in cache /\ phase' = "extract"
         /\ UNCHANGED <<offered,chosen,installed,previous,before,material,approved,cache>>
VerifyHash == /\ phase = "download" /\ phase' = "extract"
              /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
VerifyFiles == /\ phase = "extract" /\ phase' = "verified"
               /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
Compile == /\ phase = "verified" /\ phase' = "compiled"
           /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
Load == /\ phase = "compiled" /\ phase' = "loaded"
        /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
CheckReferences == /\ phase = "loaded" /\ required \subseteq candidate
                   /\ phase' = "ready" /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
Backup == /\ phase = "ready" /\ phase' = "replace"
          /\ previous' = installed /\ installed' = 0
          /\ UNCHANGED <<offered,chosen,before,material>>
Publish == /\ phase = "replace" /\ phase' = "published" /\ installed' = chosen
           /\ cache' = cache \cup {chosen} /\ UNCHANGED approved
           /\ UNCHANGED <<offered,chosen,previous,before,material>>
Fail == /\ phase \in {"config","index","confirm","fetch","download","extract","verified","compiled","loaded","ready","replace"} /\ phase' = "idle"
        /\ installed' = IF phase = "replace" THEN previous ELSE installed
        /\ previous' = 0 /\ UNCHANGED <<offered,chosen,before,material>>
Finish == /\ phase = "published" /\ phase' = "idle" /\ previous' = 0 /\ material' = installed
          /\ UNCHANGED <<offered,chosen,installed,before>>
Step == Drop \/ ReadIndex \/ Select \/ Confirm \/ Fetch \/ Reuse \/ Publish
        \/ ((VerifyHash \/ VerifyFiles \/ Compile \/ Load \/ CheckReferences \/ Backup \/ Fail \/ Finish)
            /\ UNCHANGED <<approved,cache>>)
Next == /\ UNCHANGED required
        /\ IF phase = "compiled" THEN candidate' \in SUBSET Shaders ELSE UNCHANGED candidate
        /\ Step
Spec == Init /\ [][Next]_vars
CompatibleSelection == chosen # 0 => /\ chosen \in Compatible \cap offered
                                    /\ \A v \in Compatible \cap offered : v <= chosen
ConfirmedSwitch == (before # 0 /\ chosen # before /\ phase \in {"fetch","download","extract","verified","compiled","loaded","ready","replace","published"}) => approved = chosen
VerifiedPublication == /\ (phase \in {"config","index","confirm","fetch","download","extract","verified","compiled","loaded","ready"} => installed = before)
                       /\ (phase = "replace" => installed = 0 /\ previous = before)
                       /\ (phase = "published" => installed = chosen /\ chosen # 0)
                       /\ (phase = "idle" => previous = 0 /\ installed \in {before,chosen})
NoLostShader == phase \in {"ready","replace","published"} => required \subseteq candidate
LiveMaterial == /\ (phase = "idle" => material = installed)
                /\ (phase # "idle" => material = before)
========================================================================
