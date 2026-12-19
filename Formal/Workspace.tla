--------------------------- MODULE Workspace ---------------------------
EXTENDS ProjectJobs, MotionContract
VARIABLES pending, captured, sameDocument, staleTracks
request == <<pending, captured, sameDocument, staleTracks>>
allVars == <<vars, request>>
WorkspaceInit == Init /\ pending = FALSE /\ captured = 0 /\ sameDocument = TRUE /\ staleTracks = {}
Capture == /\ phase = "idle" /\ ~pending /\ pending' = TRUE /\ captured' = scene
           /\ sameDocument' = TRUE /\ staleTracks' = {} /\ UNCHANGED vars
CanApply == phase = "idle" /\ ValidBatch(sameDocument, staleTracks, {1}, FALSE)
Deliver == /\ pending /\ pending' = FALSE /\ UNCHANGED <<captured, sameDocument, staleTracks>>
           /\ scene' = IF CanApply THEN 1 - scene ELSE scene
           /\ UNCHANGED <<job, phase, project, movie, view, before, staged, canceled, conflict, savedScene, bone, fileBone>>
Work ==
    /\ Next
    /\ sameDocument' = IF pending /\ Prepare /\ job = "open" THEN FALSE ELSE sameDocument
    /\ staleTracks' = IF pending /\ (Edit \/ InvalidateBake \/ (Commit /\ job = "bake"))
                      THEN {1} ELSE staleTracks
    /\ UNCHANGED <<pending, captured>>
WorkspaceNext == Work \/ Capture \/ Deliver
WorkspaceSpec == WorkspaceInit /\ [][WorkspaceNext]_allVars
IdleSnapshot == pending /\ CanApply => captured = scene
Delivery == [][(pending /\ ~pending') =>
    IF phase # "idle" \/ ~sameDocument \/ 1 \in staleTracks
    THEN UNCHANGED vars
    ELSE scene' = 1 - captured /\ UNCHANGED <<project, movie, savedScene, view, bone, fileBone>>]_allVars
=========================================================================
