--------------------------- MODULE VpmInstall ---------------------------
EXTENDS Naturals, FiniteSets
VARIABLES phase, offered, chosen, installed, previous, before, material
vars == <<phase, offered, chosen, installed, previous, before, material>>
Versions == {1, 2, 3}
Compatible == {1, 2}
Init == /\ phase = "idle" /\ offered = {} /\ chosen = 0
        /\ installed = 0 /\ previous = 0 /\ before = 0 /\ material = 0
Drop == /\ phase = "idle" /\ phase' = "config"
        /\ before' = installed /\ chosen' = 0 /\ offered' = {}
        /\ UNCHANGED <<installed,previous,material>>
ReadIndex == /\ phase = "config" /\ phase' = "index"
             /\ offered' \in SUBSET Versions
             /\ UNCHANGED <<chosen,installed,previous,before,material>>
Select == /\ phase = "index" /\ offered \cap Compatible # {}
          /\ chosen' \in offered \cap Compatible
          /\ \A v \in offered \cap Compatible : v <= chosen'
          /\ phase' = "download" /\ UNCHANGED <<offered,installed,previous,before,material>>
VerifyHash == /\ phase = "download" /\ phase' = "extract"
              /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
VerifyFiles == /\ phase = "extract" /\ phase' = "verified"
               /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
Compile == /\ phase = "verified" /\ phase' = "compiled"
           /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
Load == /\ phase = "compiled" /\ phase' = "loaded"
        /\ UNCHANGED <<offered,chosen,installed,previous,before,material>>
Backup == /\ phase = "loaded" /\ phase' = "replace"
          /\ previous' = installed /\ installed' = 0
          /\ UNCHANGED <<offered,chosen,before,material>>
Publish == /\ phase = "replace" /\ phase' = "published" /\ installed' = chosen
           /\ UNCHANGED <<offered,chosen,previous,before,material>>
Fail == /\ phase \in {"config","index","download","extract","verified","compiled","loaded","replace"} /\ phase' = "idle"
        /\ installed' = IF phase = "replace" THEN previous ELSE installed
        /\ previous' = 0 /\ UNCHANGED <<offered,chosen,before,material>>
Finish == /\ phase = "published" /\ phase' = "idle" /\ previous' = 0 /\ material' = installed
          /\ UNCHANGED <<offered,chosen,installed,before>>
Next == Drop \/ ReadIndex \/ Select \/ VerifyHash \/ VerifyFiles \/ Compile \/ Load \/ Backup \/ Publish \/ Fail \/ Finish
Spec == Init /\ [][Next]_vars
CompatibleSelection == chosen # 0 => /\ chosen \in Compatible \cap offered
                                    /\ \A v \in Compatible \cap offered : v <= chosen
VerifiedPublication == /\ (phase \in {"config","index","download","extract","verified","compiled","loaded"} => installed = before)
                       /\ (phase = "replace" => installed = 0 /\ previous = before)
                       /\ (phase = "published" => installed = chosen /\ chosen # 0)
                       /\ (phase = "idle" => previous = 0 /\ installed \in {before,chosen})
LiveMaterial == /\ (phase = "idle" => material = installed)
                /\ (phase # "idle" => material = before)
========================================================================
