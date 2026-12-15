--------------------------- MODULE ShaderCompile ----------------------------
VARIABLES phase, cached, compiled, sourcePublished, cacheWritten
vars == <<phase, cached, compiled, sourcePublished, cacheWritten>>
Init == /\ phase = "lookup"
        /\ cached \in {"disabled", "missing", "wrongKey", "corrupt", "invalidSize", "valid"}
        /\ compiled = "none" /\ sourcePublished = FALSE /\ cacheWritten = FALSE

Lookup == /\ phase = "lookup"
          /\ compiled' = IF cached = "valid" THEN "reused" ELSE "none"
          /\ phase' = IF compiled' = "none" THEN "build" ELSE "checked"
          /\ UNCHANGED <<sourcePublished, cacheWritten>>
Build == /\ phase = "build" /\ compiled' = "built" /\ phase' = "checked"
         /\ UNCHANGED <<sourcePublished, cacheWritten>>
Cancel == /\ phase \in {"lookup", "checked"} /\ phase' = "canceled"
          /\ UNCHANGED <<compiled, sourcePublished, cacheWritten>>
Fail == /\ phase \in {"build", "checked"} /\ phase' = "failed"
        /\ UNCHANGED <<compiled, sourcePublished, cacheWritten>>
PublishSource == /\ phase = "checked" /\ sourcePublished' = TRUE
                 /\ phase' = IF compiled = "built" /\ cached # "disabled" THEN "cache" ELSE "result"
                 /\ UNCHANGED <<compiled, cacheWritten>>
WriteCache == /\ phase = "cache" /\ cacheWritten' \in BOOLEAN /\ phase' = "result"
              /\ UNCHANGED <<compiled, sourcePublished>>
Next == /\ UNCHANGED cached
        /\ (Lookup \/ Build \/ Cancel \/ Fail \/ PublishSource \/ WriteCache
            \/ (phase \in {"result", "failed", "canceled"} /\ UNCHANGED vars))
Spec == Init /\ [][Next]_vars
VerifiedReuse == /\ (compiled = "reused" => cached = "valid")
                 /\ (cached = "valid" => phase # "build" /\ ~cacheWritten)
Publication == /\ (phase = "result" => sourcePublished /\ compiled # "none")
               /\ (phase \in {"failed", "canceled"} => ~sourcePublished /\ ~cacheWritten)
               /\ (cacheWritten => sourcePublished /\ compiled = "built" /\ cached # "disabled")
OptionalCache == [][phase = "cache" => phase' = "result"]_vars
===========================================================================
