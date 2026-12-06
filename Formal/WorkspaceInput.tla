--------------------------- MODULE WorkspaceInput ---------------------------
VARIABLES dialog, operation, enabled
vars == <<dialog, operation, enabled>>
Init == /\ dialog = FALSE /\ operation = FALSE /\ enabled = TRUE

OpenDialog == /\ ~dialog /\ dialog' = TRUE /\ enabled' = FALSE /\ UNCHANGED operation
CloseDialog == /\ dialog /\ dialog' = FALSE /\ enabled' = ~operation /\ UNCHANGED operation
BeginOperation == /\ ~operation /\ operation' = TRUE /\ enabled' = FALSE /\ UNCHANGED dialog
EndOperation == /\ operation /\ operation' = FALSE /\ enabled' = ~dialog /\ UNCHANGED dialog

Next == OpenDialog \/ CloseDialog \/ BeginOperation \/ EndOperation
Spec == Init /\ [][Next]_vars
WorkspaceAvailable == enabled = (~dialog /\ ~operation)
=============================================================================
