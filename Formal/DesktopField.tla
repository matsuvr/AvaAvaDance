-------------------------- MODULE DesktopField --------------------------
EXTENDS Naturals, Sequences
VARIABLES doc, owner, field, phase, queue, required, committed, bad
vars == <<doc, owner, field, phase, queue, required, committed, bad>>
Init == /\ doc = 0 /\ owner = 0 /\ field = "idle" /\ phase = "open"
        /\ queue = <<>> /\ required = FALSE /\ committed = FALSE /\ bad = FALSE
Focus == /\ phase = "open" /\ field = "idle" /\ queue = <<>>
         /\ owner' = doc /\ field' = "clean" /\ committed' = FALSE
         /\ UNCHANGED <<doc, phase, queue, required, bad>>
Type == /\ phase = "open" /\ field # "idle" /\ field' \in {"clean","valid","invalid"}
        /\ UNCHANGED <<doc,owner,phase,queue,required,committed,bad>>
Flush == IF field = "valid" THEN Append(queue, <<"set",owner,field>>) ELSE queue
Blur == /\ phase = "open" /\ field # "idle" /\ queue' = Flush /\ field' = "idle"
        /\ UNCHANGED <<doc,owner,phase,required,committed,bad>>
RequestClose == /\ phase = "open" /\ phase' = "closing" /\ field' = "idle"
                /\ queue' = Append(Flush, <<"close",doc,"idle">>)
                /\ required' = ((field = "valid" /\ owner = doc) \/
                      (\E i \in 1..Len(queue): queue[i] = <<"set",doc,"valid">>))
                /\ UNCHANGED <<doc,owner,committed,bad>>
Replace == /\ phase # "closed" /\ doc < 2 /\ doc' = doc+1
           /\ committed' = FALSE /\ required' = FALSE
           /\ UNCHANGED <<owner,field,phase,queue,bad>>
Destroy == /\ phase # "closed" /\ phase' = "closed" /\ queue' = <<>>
           /\ field' = "idle" /\ required' = FALSE
           /\ UNCHANGED <<doc,owner,committed,bad>>
Dispatch == /\ queue # <<>> /\ queue' = Tail(queue)
            /\ LET event == Head(queue)
                   write == event[1] = "set" /\ event[2] = doc
                   close == event[1] = "close"
               IN /\ committed' = (committed \/ write)
                  /\ phase' = IF close THEN "closed" ELSE phase
                  /\ bad' = (bad \/ (write /\ (committed \/ event[3] # "valid"))
                                 \/ (close /\ required /\ ~committed))
            /\ UNCHANGED <<doc,owner,field,required>>
Next == Focus \/ Type \/ Blur \/ RequestClose \/ Replace \/ Destroy \/ Dispatch \/
        (phase = "closed" /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Ordered == /\ ~bad /\ (phase = "closed" => queue = <<>>)
           /\ (phase = "closing" => queue # <<>> /\ queue[Len(queue)][1] = "close")
==========================================================================
