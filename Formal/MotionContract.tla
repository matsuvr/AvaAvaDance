------------------------- MODULE MotionContract -------------------------
ValidBatch(sameDocument, staleTargets, requested, badValue) ==
    sameDocument /\ requested \cap staleTargets = {} /\ ~badValue
=========================================================================
