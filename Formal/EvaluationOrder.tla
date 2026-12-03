------------------------ MODULE EvaluationOrder ------------------------
EXTENDS Naturals, Sequences, TLC
VARIABLES dep2, dep3, priority, removeBefore, removeDuring, queue, called, disabled
vars == <<dep2,dep3,priority,removeBefore,removeDuring,queue,called,disabled>>
Hooks == 1..3
Deps(h) == CASE h = 1 -> {} [] h = 2 -> dep2 [] OTHER -> dep3
Rank(h) == IF priority = 0 THEN h ELSE 4-h
RECURSIVE Sorted(_)
Sorted(todo) == IF todo = {} THEN <<>> ELSE
    LET ready == {h \in todo : Deps(h) \cap todo = {}}
        h == CHOOSE x \in ready : \A y \in ready : Rank(x) <= Rank(y)
    IN <<h>> \o Sorted(todo \ {h})
Init == /\ dep2 \in SUBSET {1} /\ dep3 \in SUBSET {1,2} /\ priority \in 0..1
        /\ removeBefore \in 0..3 /\ removeDuring \in 0..3
        /\ queue = Sorted(Hooks) /\ called = <<>> /\ disabled = {removeBefore}
Dispatch == /\ queue # <<>>
            /\ LET h == Head(queue) IN
               /\ called' = IF h \in disabled THEN called ELSE Append(called,h)
               /\ disabled' = IF called = <<>> /\ h \notin disabled
                              THEN disabled \cup {removeDuring} ELSE disabled
            /\ queue' = Tail(queue)
            /\ UNCHANGED <<dep2,dep3,priority,removeBefore,removeDuring>>
Next == Dispatch \/ (queue = <<>> /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Ordered == /\ \A i \in 1..Len(called) : called[i] # removeBefore
           /\ \A i,j \in 1..Len(called) : i < j =>
                called[i] # called[j] /\ called[j] \notin Deps(called[i])
Encode(s) == (IF 1 \in s THEN 1 ELSE 0) + (IF 2 \in s THEN 2 ELSE 0)
Replay == queue # <<>> \/ PrintT(<<"hooks", Encode(dep2), Encode(dep3), priority,
                                 removeBefore, removeDuring>> \o called)
=========================================================================
