-------------------------- MODULE WindowsInstaller --------------------------
VARIABLES signingRequested, store, original, phase, candidate, output
vars == <<signingRequested, store, original, phase, candidate, output>>

Init == /\ signingRequested \in BOOLEAN
        /\ store \in BOOLEAN
        /\ original \in {"absent", "prior"}
        /\ phase = IF store /\ signingRequested THEN "failed" ELSE "start"
        /\ candidate = "absent"
        /\ output = original

Pack == /\ phase = "start"
        /\ candidate' \in {"absent", IF store THEN "storeUnsigned" ELSE "unsigned"}
        /\ phase' = IF candidate' # "absent" THEN "packed" ELSE "failed"
        /\ UNCHANGED output

Sign == /\ phase = "packed" /\ signingRequested
        /\ candidate' \in {"absent", "signed"}
        /\ phase' = IF candidate' = "signed" THEN "signed" ELSE "failed"
        /\ UNCHANGED output

Publish == /\ (~signingRequested /\ phase = "packed") \/ phase = "signed"
           /\ phase' \in {"published", "failed"}
           /\ output' = IF phase' = "published" THEN candidate ELSE output
           /\ candidate' = "absent"

Next == /\ UNCHANGED <<signingRequested, store, original>>
        /\ (Pack \/ Sign \/ Publish \/ (phase \in {"published", "failed"} /\ UNCHANGED vars))

Spec == Init /\ [][Next]_vars

OriginalUntilPublished == phase # "published" => output = original
PublishedPackageReady == phase = "published" =>
    /\ (store => ~signingRequested /\ output = "storeUnsigned")
    /\ (~store => output = (IF signingRequested THEN "signed" ELSE "unsigned"))
NoStagedPackageAfterExit == phase \in {"published", "failed"} => candidate = "absent"
=============================================================================
