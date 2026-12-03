-------------------------- MODULE WindowsInstaller --------------------------
EXTENDS Naturals
CONSTANTS Absent, Prior, New, Foreign
VARIABLES operation, original, userFiles, busy, phase, active, registered,
          staged, retired, retiredUserFiles
vars == <<operation, original, userFiles, busy, phase, active, registered,
          staged, retired, retiredUserFiles>>

Init == /\ operation \in {"install", "uninstall"}
        /\ original \in {Absent, Prior, Foreign}
        /\ userFiles \in BOOLEAN
        /\ busy \in BOOLEAN
        /\ active = original
        /\ registered = (original = Prior)
        /\ phase = "start"
        /\ staged = Absent
        /\ retired = Absent
        /\ retiredUserFiles = FALSE

Reject == /\ phase = "start"
          /\ busy \/ original = Foreign \/ (operation = "uninstall" /\ original = Absent)
          /\ phase' = "failed"
          /\ UNCHANGED <<active, registered, staged, retired, retiredUserFiles>>

Prepare == /\ phase = "start" /\ operation = "install" /\ ~busy /\ original # Foreign
           /\ staged' \in {Absent, New}
           /\ phase' = IF staged' = New THEN "ready" ELSE "failed"
           /\ UNCHANGED <<active, registered, retired, retiredUserFiles>>

Retire == /\ (phase = "ready" /\ active = Prior)
              \/ (phase = "start" /\ operation = "uninstall" /\ ~busy /\ active = Prior)
          /\ phase' \in {"failed", "retired"}
          /\ staged' = IF phase' = "failed" THEN Absent ELSE staged
          /\ active' = IF phase' = "retired" THEN Absent ELSE active
          /\ retired' = IF phase' = "retired" THEN active ELSE Absent
          /\ retiredUserFiles' = (phase' = "retired" /\ userFiles)
          /\ UNCHANGED registered

PublishFiles == /\ operation = "install" /\ phase \in {"ready", "retired"} /\ active = Absent
                /\ phase' = "publishing" /\ active' = staged /\ staged' = Absent
                /\ UNCHANGED <<registered, retired, retiredUserFiles>>

Rollback == /\ phase \in {"publishing", "retired"} \/ (phase = "ready" /\ active = Absent)
            /\ phase' = "failed" /\ active' = retired /\ retired' = Absent
            /\ retiredUserFiles' = FALSE /\ staged' = Absent
            /\ UNCHANGED registered

Commit == /\ (phase = "publishing" /\ operation = "install")
             \/ (phase = "retired" /\ operation = "uninstall")
          /\ phase' = "committed" /\ registered' = (operation = "install")
          /\ UNCHANGED <<active, staged, retired, retiredUserFiles>>

CleanUp == /\ phase = "committed" /\ phase' = "done"
           /\ retired' \in (IF retiredUserFiles THEN {retired} ELSE {Absent, retired})
           /\ UNCHANGED <<active, staged, registered, retiredUserFiles>>

Next == /\ UNCHANGED <<operation, original, userFiles, busy>>
        /\ (Reject \/ Prepare \/ Retire \/ PublishFiles \/ Rollback \/ Commit \/ CleanUp
            \/ (phase \in {"done", "failed"} /\ UNCHANGED vars))
Spec == Init /\ [][Next]_vars

FailedLeavesOriginal == phase = "failed" => active = original /\ registered = (original = Prior)
RegistrationMatchesActive == phase \in {"done", "failed", "committed"} => registered = (active \in {Prior, New})
CommitPublishesCompletePayload == phase \in {"done", "committed"} => active = (IF operation = "install" THEN New ELSE Absent)
UnownedFilesKept == (original = Prior /\ userFiles) => (active = Prior \/ (retired # Absent /\ retiredUserFiles))
NoMutationWhileBusy == busy => active = original /\ staged = Absent /\ retired = Absent
=============================================================================
