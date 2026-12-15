------------------------------ MODULE Backdrop -------------------------------
EXTENDS Integers
VARIABLES phase, current, previous, future, candidate, saved, requested, decoded, texture, published, draft
vars == <<phase, current, previous, future, candidate, saved, requested, decoded, texture, published, draft>>
Sources == {"none", "A", "B"}
States == Sources \cup {"empty"}
Document == <<current, previous, future, saved>>
Preparing == phase \in {"load", "undo", "redo", "reopen"}
Output == <<requested, decoded, texture, published>>
Init == /\ phase = "idle" /\ current = "none" /\ previous = "empty" /\ future = "empty"
        /\ candidate = "empty" /\ saved = "none" /\ draft = FALSE
        /\ requested = -1 /\ decoded = -1 /\ texture = FALSE /\ published = <<>>
Begin == /\ phase = "idle"
         /\ \/ /\ phase' = "load" /\ candidate' \in {"A", "B"}
            \/ /\ phase' = "undo" /\ previous # "empty" /\ candidate' = previous
            \/ /\ phase' = "redo" /\ future # "empty" /\ candidate' = future
            \/ /\ phase' = "reopen" /\ candidate' = saved
         /\ UNCHANGED <<Document, Output, draft>>
Commit == /\ Preparing /\ current' = candidate /\ candidate' = "empty" /\ phase' = "idle"
          /\ previous' = IF phase \in {"load", "redo"} THEN current ELSE "empty"
          /\ future' = IF phase = "undo" THEN current ELSE "empty"
          /\ requested' = IF candidate = "none" THEN -1 ELSE 0
          /\ decoded' = requested' /\ texture' = (candidate # "none")
          /\ UNCHANGED <<published, saved, draft>>
Reject == /\ Preparing /\ phase' = "idle" /\ candidate' = "empty"
          /\ UNCHANGED <<Document, Output, draft>>
Save == /\ phase = "idle" /\ saved' = current
        /\ UNCHANGED <<phase, current, previous, future, candidate, Output, draft>>
Edit == /\ phase = "idle" /\ draft' = ~draft
        /\ UNCHANGED <<phase, Document, candidate, Output>>
Seek == /\ phase = "idle" /\ current # "none" /\ requested' \in 0..2 /\ phase' = "waiting"
        /\ decoded' = IF requested' = requested THEN decoded ELSE -1
        /\ texture' = (requested' = requested /\ texture)
        /\ UNCHANGED <<Document, candidate, published, draft>>
Ready == /\ phase = "waiting" /\ decoded' \in 0..2 /\ texture' \in BOOLEAN
         /\ UNCHANGED <<phase, Document, candidate, requested, published, draft>>
Publish == /\ phase = "waiting" /\ requested = decoded /\ texture /\ published' = <<current, decoded>> /\ phase' = "idle"
           /\ UNCHANGED <<Document, candidate, requested, decoded, texture, draft>>
Timeout == /\ phase = "waiting" /\ phase' = "idle" /\ UNCHANGED <<Document, candidate, Output, draft>>
Close == /\ phase = "idle" /\ current # "none" /\ phase' = "draining"
         /\ UNCHANGED <<Document, candidate, Output, draft>>
ReleaseVideo ==
    /\ \/ /\ phase = "draining" /\ phase' = "stopping" /\ current' = current
          /\ decoded' \in {decoded, requested}
       \/ /\ phase = "stopping" /\ phase' = "destroying" /\ current' = "none" /\ decoded' = decoded
       \/ /\ phase = "destroying" /\ phase' = "closed" /\ current' = current /\ decoded' = decoded
    /\ UNCHANGED <<previous, future, saved, candidate, requested, texture, published, draft>>
Next == Begin \/ Commit \/ Reject \/ Save \/ Edit \/ Seek \/ Ready \/ Publish \/ Timeout \/
        Close \/ ReleaseVideo \/ (phase = "closed" /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars /\ WF_vars(ReleaseVideo)
Valid == /\ current \in Sources /\ saved \in Sources /\ previous \in States /\ future \in States
         /\ (Preparing <=> candidate # "empty")
         /\ (phase \in {"destroying", "closed"} => current = "none")
Shutdown == (phase = "draining") ~> (phase = "closed")
Atomic == [][(Reject => UNCHANGED Document) /\ (Commit => current' = candidate) /\
             (Commit /\ phase = "undo" => current' = previous /\ future' = current) /\
             (Commit /\ phase = "redo" => current' = future /\ previous' = current) /\
             (Save => saved' = current)]_vars
ConsistentOutput == [][(phase = "waiting" => UNCHANGED <<draft, Document>>) /\
                       (published' # published => phase = "waiting" /\ texture /\ requested = decoded /\
                                                  published' = <<current, requested>>) /\
                       (phase' = "waiting" /\ requested' # requested => decoded' = -1)]_vars
=============================================================================
