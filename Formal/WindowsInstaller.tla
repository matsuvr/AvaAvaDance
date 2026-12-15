-------------------------- MODULE WindowsInstaller --------------------------
VARIABLES signingRequested, original, phase, candidate, output
vars == <<signingRequested, original, phase, candidate, output>>

Init == /\ signingRequested \in BOOLEAN
        /\ original \in {"absent", "prior"}
        /\ phase = "start"
        /\ candidate = "absent"
        /\ output = original

Pack == /\ phase = "start"
        /\ candidate' \in {"absent", "unsigned"}
        /\ phase' = IF candidate' = "unsigned" THEN "packed" ELSE "failed"
        /\ UNCHANGED output

Sign == /\ phase = "packed" /\ signingRequested
        /\ candidate' \in {"absent", "signed"}
        /\ phase' = IF candidate' = "signed" THEN "signed" ELSE "failed"
        /\ UNCHANGED output

Publish == /\ (~signingRequested /\ phase = "packed") \/ phase = "signed"
           /\ phase' \in {"published", "failed"}
           /\ output' = IF phase' = "published" THEN candidate ELSE output
           /\ candidate' = "absent"

Next == /\ UNCHANGED <<signingRequested, original>>
        /\ (Pack \/ Sign \/ Publish \/ (phase \in {"published", "failed"} /\ UNCHANGED vars))

Spec == Init /\ [][Next]_vars

OriginalUntilPublished == phase # "published" => output = original
PublishedPackageReady == phase = "published" => output = (IF signingRequested THEN "signed" ELSE "unsigned")
NoStagedPackageAfterExit == phase \in {"published", "failed"} => candidate = "absent"
=============================================================================
