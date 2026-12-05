--------------------------- MODULE EffectImport ----------------------------
Kinds == {"embedded", "package", "direct"}
Locations == {"inside", "outside", "linked", "network"}
VARIABLES origin, location, fitting, image, commented, phase, read, watched, resources, frozen, saved
vars == <<origin, location, fitting, image, commented, phase, read, watched, resources, frozen, saved>>
Init == /\ origin \in Kinds /\ location \in Locations /\ fitting \in BOOLEAN /\ image \in BOOLEAN
        /\ commented \in BOOLEAN /\ saved = "none"
        /\ phase = "new" /\ read = FALSE /\ watched = FALSE /\ resources = {} /\ frozen = FALSE
Input == <<origin,location,fitting,image,commented>>
ReadLocal == /\ phase = "new" /\ origin = "direct" /\ location = "inside" /\ fitting /\ ~commented
             /\ phase' = "validate" /\ read' = TRUE /\ UNCHANGED <<Input,watched,resources,frozen,saved>>
Restore == /\ phase = "new" /\ fitting /\ (origin = "embedded" \/ location = "inside" \/ commented)
           /\ (origin # "direct" \/ commented)
           /\ phase' = "validate" /\ UNCHANGED <<Input,read,watched,resources,frozen,saved>>
Reject == /\ ((phase = "new" /\ (~fitting \/ (origin # "embedded" /\ location # "inside" /\ ~commented))) \/ (phase = "validate" /\ ~image))
          /\ phase' = "rejected" /\ UNCHANGED <<Input,read,watched,resources,frozen,saved>>
Commit == /\ phase = "validate" /\ image /\ phase' = "ready" /\ watched' = (origin = "direct")
          /\ UNCHANGED <<Input,read,resources,frozen,saved>>
Save == /\ phase = "ready" /\ saved' = "portable" /\ UNCHANGED <<Input,phase,read,watched,resources,frozen>>
Add(r) == /\ ~frozen /\ resources' = resources \cup {r} /\ UNCHANGED <<Input,phase,read,watched,frozen,saved>>
Render == /\ ~frozen /\ frozen' = TRUE /\ UNCHANGED <<Input,phase,read,watched,resources,saved>>
Next == ReadLocal \/ Restore \/ Reject \/ Commit \/ Save \/ Render \/ (\E r \in {1,2}: Add(r))
Spec == Init /\ [][Next]_vars
SafeRead == read => origin = "direct" /\ location = "inside" /\ fitting /\ ~commented
SafeWatch == watched => origin = "direct" /\ phase = "ready"
PortableSave == saved \in {"none", "portable"}
NoLateResources == [][(frozen => frozen' /\ UNCHANGED resources)]_vars
===========================================================================
