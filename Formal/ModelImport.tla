---------------------------- MODULE ModelImport ----------------------------
EXTENDS Naturals, Sequences
VARIABLES phase, before, order, selected, candidate, source, rig, front, parts, shader
vars == <<phase,before,order,selected,candidate,source,rig,front,parts,shader>>
Packages == {"humanoidFbx","meshPrefab","multiFbx","mixed","instances"}
Parts(s) == CASE s = "mixed" -> <<"body","mesh">>
              [] s = "instances" -> <<"body","gemLeft","gemRight">>
              [] s = "multiFbx" -> <<"body","coat">>
              [] OTHER -> <<"body">>
Eligible == source \in {"restore","effect"} \/ (source \in (Packages \cup {"vrm","gltf"}) /\ rig = "valid")
RejectedSources == {"otherFbx","badGltfResource","multipleDrop","unsupportedMmd","invalidMesh"}
Init == /\ phase = "read" /\ order \in {<<>>,<<1>>,<<1,2>>}
        /\ selected \in IF order = <<>> THEN {0} ELSE {order[i] : i \in DOMAIN order}
        /\ source \in Packages \cup {"vrm","gltf","restore","effect"} \cup RejectedSources
        /\ rig \in {"missingBones","invalidAvatar","valid"}
        /\ front \in {"forward","right"}
        /\ parts = <<>> /\ shader = "original"
        /\ before = [order |-> order, selected |-> selected, front |-> front] /\ candidate = "none"
Decode == /\ phase = "read" /\ source \notin RejectedSources /\ phase' = "validate" /\ candidate' = "private"
          /\ UNCHANGED <<before,order,selected,source,rig,front,parts,shader>>
JoinParts == /\ phase = "validate" /\ source \in Packages /\ rig = "valid" /\ phase' = "joined"
             /\ parts' = Parts(source) /\ UNCHANGED <<before,order,selected,candidate,source,rig,front,shader>>
Prompt == /\ phase = "joined" /\ phase' = "confirmShader"
          /\ UNCHANGED <<before,order,selected,candidate,source,rig,front,parts,shader>>
PrepareShaders == /\ phase \in {"joined","confirmShader"} /\ phase' = "shaders" /\ shader' = "staged"
                  /\ UNCHANGED <<before,order,selected,candidate,source,rig,front,parts>>
Attach == /\ phase = (IF source \in Packages THEN "shaders" ELSE "validate")
          /\ (source \notin {"vrm","gltf"} \/ rig = "valid") /\ Len(order) < 2 /\ phase' = "binding"
          /\ order' = Append(order,3) /\ selected' = 3 /\ candidate' = "attached" /\ UNCHANGED <<before,source,rig,front,parts,shader>>
Finish == /\ phase = "binding" /\ phase' = "done" /\ UNCHANGED <<before,order,selected,candidate,source,rig,parts>>
          /\ shader' = IF shader = "staged" THEN "new" ELSE shader
          /\ front' \in IF before.order = <<>> THEN {"forward","right"} ELSE {front}
Reject == /\ phase \in {"read","shaders","joined","validate","confirmShader","binding"} /\ phase' = "failed"
          /\ order' = IF phase = "binding" THEN SubSeq(order,1,Len(order)-1) ELSE order
          /\ selected' = IF phase = "binding" THEN before.selected ELSE selected
          /\ candidate' = "none" /\ parts' = <<>> /\ shader' = "original" /\ UNCHANGED <<before,source,rig,front>>
Next == Decode \/ Prompt \/ PrepareShaders \/ JoinParts \/ Attach \/ Finish \/ Reject \/ (phase \in {"done","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Validated == /\ (source \in RejectedSources => phase \in {"read","failed"})
             /\ (phase \in {"confirmShader","shaders","joined","binding","done"} => Eligible)
Preserved == phase \in {"read","confirmShader","shaders","joined","validate","failed"} => order = before.order /\ selected = before.selected
Committed == phase = "done" => Eligible /\ order = Append(before.order,3) /\ selected = 3 /\ candidate = "attached"
Released == phase = "failed" => candidate = "none" /\ shader = "original" /\ parts = <<>>
Assembled == (source \in Packages /\ phase \in {"confirmShader","shaders","binding","done"}) => parts = Parts(source)
ShaderPublished == (shader = "new") <=> (phase = "done" /\ source \in Packages)
Capacity == Len(order) <= 2
StableCamera == (before.order # <<>> \/ phase # "done") => front = before.front
=========================================================================
