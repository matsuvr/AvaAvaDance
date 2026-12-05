--------------------------- MODULE ShaderCompile ----------------------------
EXTENDS Naturals
VARIABLES phase, scratch, output, attempts
vars == <<phase,scratch,output,attempts>>
MaxAttempts == 3
Init == /\ phase = "prepare" /\ scratch = TRUE /\ output = FALSE /\ attempts = 0
Launch == /\ phase = "prepare" /\ phase' = "run" /\ UNCHANGED <<scratch,output,attempts>>
Convert == /\ phase = "run" /\ phase' = "cleanup" /\ output' = TRUE /\ UNCHANGED <<scratch,attempts>>
Fail == /\ phase \in {"prepare","run"} /\ phase' = "cleanup" /\ UNCHANGED <<scratch,output,attempts>>
Delete == /\ phase = "cleanup" /\ scratch' = FALSE
          /\ phase' = (IF output THEN "result" ELSE "failed") /\ UNCHANGED <<attempts,output>>
Locked == /\ phase = "cleanup" /\ attempts < MaxAttempts /\ attempts' = attempts + 1
          /\ phase' = (IF attempts' = MaxAttempts THEN "cleanupFailed" ELSE phase)
          /\ UNCHANGED <<scratch,output>>
Next == Launch \/ Convert \/ Fail \/ Delete \/ Locked
Spec == Init /\ [][Next]_vars
NoProjectOnReturn == phase \in {"result","failed"} => ~scratch
NoResultWithoutOutput == phase = "result" => output
LockRetriesExhausted == phase = "cleanupFailed" => attempts = MaxAttempts
===========================================================================
