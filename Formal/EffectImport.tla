--------------------------- MODULE EffectImport ----------------------------
EXTENDS Naturals, TLC
VARIABLES origin, reference, fitting, image, commented, phase, read, local, watch, saved, resources
inputs == <<origin, reference, fitting, image, commented>>
vars == <<inputs, phase, read, local, watch, saved, resources>>
Paths == 0..6
Relative == reference \in {0, 1}
NeedsImage == origin # "embedded" /\ ~commented
Linked == 7
ValidImage == commented \/ (image /\ (origin = "embedded" \/ Relative))
Init == /\ phase = "new" /\ read = FALSE /\ local = FALSE /\ saved = {} /\ resources = {}
        /\ \/ /\ origin \in {"direct", "package"}
              /\ reference \in IF origin = "direct" THEN Paths \cup {Linked} ELSE Paths
              /\ fitting \in BOOLEAN /\ image \in BOOLEAN /\ commented \in BOOLEAN /\ watch \in BOOLEAN
           \/ /\ origin = "embedded" /\ reference = 0 /\ commented = FALSE
              /\ fitting \in BOOLEAN /\ image \in BOOLEAN /\ watch = FALSE
           \/ /\ origin = "effekseer" /\ reference = 0 /\ commented = FALSE
              /\ fitting = TRUE /\ image = TRUE /\ watch = FALSE
Load == /\ phase = "new" /\ origin # "effekseer"
        /\ read' = (origin = "direct" /\ NeedsImage /\ Relative /\ fitting)
        /\ phase' = IF fitting /\ ValidImage THEN "ready" ELSE "rejected"
        /\ local' = (phase' = "ready" /\ origin = "direct")
        /\ UNCHANGED <<watch, saved, resources>>
Save == /\ phase = "ready" /\ phase' = "saved"
        /\ saved' = (IF local THEN {"absolute", "dependencies", "source", "images"} ELSE {"source", "images"})
                     \ {"absolute", "dependencies"}
        /\ UNCHANGED <<read, local, watch, resources>>
Reopen == /\ phase = "saved" /\ phase' = "restored"
          /\ local' = ("absolute" \in saved) /\ UNCHANGED <<read, watch, saved, resources>>
Toggle == /\ phase \in {"ready", "saved", "restored"} /\ watch' = ~watch
          /\ UNCHANGED <<phase, read, local, saved, resources>>
QueueEffect == /\ origin = "effekseer"
               /\ UNCHANGED <<read, local, watch, saved>>
               /\ \/ /\ phase = "new" /\ phase' = "sealed" /\ UNCHANGED resources
                  \/ /\ UNCHANGED phase /\ \E r \in {1, 2} :
                        resources' = IF phase = "sealed" THEN resources ELSE resources \cup {r}
Next == /\ UNCHANGED inputs
        /\ (Load \/ Save \/ Reopen \/ Toggle \/ QueueEffect \/ (phase = "rejected" /\ UNCHANGED vars))
Spec == Init /\ [][Next]_vars
SafeRead == /\ (read => origin = "direct" /\ reference \in {0, 1} /\ fitting /\ ~commented)
            /\ (phase = "ready" => fitting /\ (commented \/ image))
SafeWatch == (watch /\ local) => origin = "direct" /\ phase \in {"ready", "saved"}
PortableSave == phase \in {"saved", "restored"} => saved = {"source", "images"}
NoLateResources == [][(phase = "sealed" => UNCHANGED resources)]_vars
Replay == IF phase = "new" /\ origin = "direct" /\ reference \in Paths /\ fitting /\ image /\ ~commented /\ watch
          THEN PrintT(<<"effectPath", reference, IF Relative THEN 1 ELSE 0>>) ELSE TRUE
===========================================================================
