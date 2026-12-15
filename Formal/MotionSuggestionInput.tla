------------------------ MODULE MotionSuggestionInput ------------------------
EXTENDS Naturals, TLC
VARIABLES open, revision, input, worker, result, checked, submitted
vars == <<open, revision, input, worker, result, checked, submitted>>
Inputs == {"empty", "fits", "overCharacters", "overTokens", "overModel"}
InitialCheck == [revision |-> 0, verdict |-> "unknown"]

Init == /\ open = TRUE /\ revision = 1 /\ input = "empty"
        /\ worker = InitialCheck /\ result = InitialCheck /\ checked = InitialCheck
        /\ submitted = FALSE

Edit(value) == /\ open /\ ~submitted /\ revision < 4 /\ input # value
               /\ revision' = revision + 1 /\ input' = value
               /\ checked' = InitialCheck
               /\ UNCHANGED <<open, worker, result, submitted>>

Begin == /\ open /\ ~submitted /\ input # "empty" /\ worker = InitialCheck
         /\ checked.revision # revision /\ result.revision # revision
         /\ worker' = [revision |-> revision, verdict |-> input] /\ result' = InitialCheck
         /\ UNCHANGED <<open, revision, input, checked, submitted>>

Finish(verdict) == /\ worker # InitialCheck
                   /\ verdict \in {worker.verdict, "failed"}
                   /\ result' = [revision |-> worker.revision, verdict |-> verdict]
                   /\ worker' = InitialCheck
                   /\ UNCHANGED <<open, revision, input, checked, submitted>>

Receive == /\ result # InitialCheck /\ result' = InitialCheck
           /\ checked' = IF open /\ result.revision = revision THEN result ELSE checked
           /\ UNCHANGED <<open, revision, input, worker, submitted>>

Enabled == open /\ ~submitted /\ checked.revision = revision /\ checked.verdict = "fits"
Submit == /\ Enabled /\ submitted' = TRUE
          /\ UNCHANGED <<open, revision, input, worker, result, checked>>

Close == /\ open /\ open' = FALSE /\ checked' = InitialCheck
         /\ UNCHANGED <<revision, input, worker, result, submitted>>
Reopen == /\ ~open /\ revision < 4 /\ open' = TRUE /\ revision' = revision + 1
          /\ input' = "empty" /\ submitted' = FALSE
          /\ UNCHANGED <<worker, result, checked>>

Next == (\E value \in Inputs : Edit(value)) \/ Begin
        \/ (\E verdict \in Inputs \cup {"failed"} : Finish(verdict))
        \/ Receive \/ Submit \/ Close \/ Reopen \/ UNCHANGED vars
Spec == Init /\ [][Next]_vars

NoStaleValidation == checked # InitialCheck => open /\ checked.revision = revision
SafeToSubmit == (Enabled \/ submitted) => input = "fits"
Replay == IF revision = 1 /\ open THEN
    \A japanese \in 0..1, chars, tokens \in 99..101, total \in 127..129 :
        LET within == IF japanese = 1 THEN chars <= 100 ELSE tokens <= 100
        IN PrintT(<<"promptUsage", japanese, chars, tokens, total,
                    IF within THEN 1 ELSE 0, IF within /\ total <= 128 THEN 1 ELSE 0>>)
    ELSE TRUE
=============================================================================
