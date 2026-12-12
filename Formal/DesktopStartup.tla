-------------------------- MODULE DesktopStartup --------------------------
VARIABLES mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating,
          player, surface, snapshot, hardware, requested, driver
appVars == <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating,
             player, surface, snapshot>>
vars == <<appVars, hardware, requested, driver>>
host == mode = "host"
starting == host /\ screen = "splash"

Init == /\ mode \in {"host", "batch", "player", "editor"}
        /\ hardware \in BOOLEAN /\ requested \in {"auto", "warp", "adapter"}
        /\ driver = IF mode \in {"host","batch"} THEN "pending" ELSE "external"
        /\ phase = "loading" /\ workspace = "none"
        /\ allowMcp \in BOOLEAN /\ mcpForcedOff \in BOOLEAN /\ mcpState = "off" /\ bridge = FALSE
        /\ screen = IF host THEN "splash" ELSE "none"
        /\ animating \in (IF host THEN BOOLEAN ELSE {FALSE})
        /\ player = "cold" /\ surface = (IF host THEN "pending" ELSE "private") /\ snapshot = FALSE

SelectDriver == /\ phase = "loading" /\ driver = "pending"
                /\ driver' = IF requested = "adapter" THEN "adapter"
                             ELSE IF requested = "warp" \/ ~hardware THEN "warp" ELSE "hardware"
                /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen,
                               animating, player, surface, snapshot, hardware, requested>>

Initialize == /\ phase = "loading" /\ mode \in {"host", "batch"} /\ driver # "pending"
              /\ phase' = "bindings" /\ workspace' = "model"
              /\ UNCHANGED <<mode, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating, player, surface, snapshot>>

StartServices == /\ phase = "bindings" /\ phase' = "ready"
                 /\ bridge' = host
                 /\ mcpState' = IF host /\ allowMcp /\ ~mcpForcedOff THEN "starting" ELSE "off"
                 /\ UNCHANGED <<mode, workspace, allowMcp, mcpForcedOff, screen, animating, player, surface, snapshot>>

Decline == /\ phase = "loading" /\ mode \in {"player", "editor"}
           /\ phase' = IF mode = "player" THEN "quitting" ELSE "ignored"
           /\ UNCHANGED <<mode, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating, player, surface, snapshot>>

Settle == /\ starting /\ animating /\ animating' = FALSE
          /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, player, surface, snapshot>>

AdvancePlayer == /\ starting /\ driver # "pending" /\ player \in {"cold", "drawing"}
                 /\ player' = IF player = "cold" THEN "drawing" ELSE "done"
                 /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating, surface, snapshot>>

ShowPlayer == /\ starting /\ player = "drawing" /\ surface = "pending"
              /\ surface' = "visible"
              /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating, player, snapshot>>

ParkPlayer == /\ starting /\ player = "done" /\ surface # "retired"
              /\ surface' = "retired"
              /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating, player, snapshot>>

ReceiveSnapshot == /\ host /\ screen \in {"splash", "dataError"} /\ phase = "ready" /\ ~snapshot /\ snapshot' = TRUE
                 /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, screen, animating, player, surface>>

Present == /\ host /\ phase = "ready" /\ screen \in {"splash", "dataError"}
           /\ surface = "retired" /\ snapshot
           /\ screen' = "workspace" /\ animating' = FALSE
           /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, player, surface, snapshot>>

DataError == /\ host /\ phase = "ready" /\ surface = "retired" /\ screen \in {"splash", "workspace"}
             /\ screen' = "dataError" /\ animating' = FALSE /\ surface' = "retired" /\ snapshot' = FALSE
             /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, mcpState, bridge, player>>

Finish(outcome) == /\ host /\ phase \in {"loading", "bindings", "ready"}
                   /\ phase' = outcome /\ screen' = IF outcome = "failed" THEN "fatalError" ELSE "closed"
                   /\ animating' = FALSE /\ mcpState' = "off" /\ bridge' = FALSE /\ surface' = "retired"
                   /\ UNCHANGED <<mode, workspace, allowMcp, mcpForcedOff, player, snapshot>>

CloseError == /\ phase = "failed" /\ phase' = "closed" /\ screen' = "closed"
              /\ UNCHANGED <<mode, workspace, allowMcp, mcpForcedOff, mcpState, bridge, animating, player, surface, snapshot>>

BindMcp(outcome) == /\ mcpState = "starting" /\ mcpState' = outcome
                    /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, bridge, screen, animating, player, surface, snapshot>>

PublishMcp(outcome) == /\ mcpState = "bound" /\ mcpState' = outcome
                       /\ UNCHANGED <<mode, phase, workspace, allowMcp, mcpForcedOff, bridge, screen, animating, player, surface, snapshot>>

SetMcp(enabled) == /\ host /\ phase = "ready"
                   /\ (enabled # allowMcp \/ (enabled /\ mcpState = "failed"))
                   /\ allowMcp' = enabled
                   /\ mcpState' = IF enabled /\ ~mcpForcedOff THEN "starting" ELSE "off"
                   /\ UNCHANGED <<mode, phase, workspace, mcpForcedOff, bridge, screen, animating, player, surface, snapshot>>

Advance == Initialize \/ StartServices \/ Decline
BindMcpOutcome == BindMcp("bound") \/ BindMcp("failed")
PublishMcpOutcome == PublishMcp("available") \/ PublishMcp("failed")
AppStep == Advance \/ Settle \/ AdvancePlayer \/ ShowPlayer \/ ParkPlayer \/ ReceiveSnapshot \/ Present
        \/ DataError \/ Finish("failed") \/ Finish("closed") \/ CloseError
        \/ BindMcpOutcome \/ PublishMcpOutcome
        \/ SetMcp(TRUE) \/ SetMcp(FALSE)
        \/ (phase \in {"ready", "quitting", "ignored", "failed", "closed"} /\ UNCHANGED vars)
Next == SelectDriver \/ (AppStep /\ UNCHANGED <<hardware, requested, driver>>)
Spec == Init /\ [][Next]_vars /\ WF_vars(SelectDriver) /\ WF_appVars(Advance) /\ WF_appVars(AdvancePlayer)
        /\ WF_appVars(ParkPlayer) /\ WF_appVars(ReceiveSnapshot) /\ WF_appVars(Present)
        /\ WF_appVars(BindMcpOutcome) /\ WF_appVars(PublishMcpOutcome)

WorkspaceIsModelOnly == /\ workspace \in {"none", "model"}
                        /\ (mode \in {"player", "editor"} => workspace = "none")
                        /\ (phase = "ready" => workspace = "model")
GraphicsDriver == /\ (phase = "ready" => driver \in {"adapter","warp","hardware"})
                  /\ (driver = "hardware" => hardware /\ requested = "auto")
                  /\ (driver = "warp" => requested = "warp" \/ (~hardware /\ requested = "auto"))
                  /\ (driver = "adapter" => requested = "adapter")
CanForward == host /\ phase = "ready" /\ allowMcp /\ ~mcpForcedOff /\ mcpState = "available"
HostedServices == /\ (mcpState # "off" => host /\ allowMcp /\ ~mcpForcedOff /\ bridge)
                  /\ (bridge = (host /\ phase = "ready"))
                  /\ (mcpState = "available" => CanForward)
SplashLifecycle == /\ ((screen = "none") = ~host)
                   /\ (animating => starting)
                   /\ (host /\ phase \in {"loading", "bindings"} => starting)
                   /\ (screen = "workspace" => phase = "ready" /\ player = "done" /\ snapshot)
                   /\ ((screen = "fatalError") = (phase = "failed"))
                   /\ ((screen = "closed") = (phase = "closed"))
NativeLifecycle == /\ (surface = "visible" => starting /\ player # "cold")
                   /\ (host /\ ~starting => surface = "retired")
                   /\ (starting /\ surface = "retired" => player = "done")
NoAnimationGate == (starting /\ phase = "ready" /\ surface = "retired" /\ snapshot) => ENABLED Present
Outcome == IF mode = "player" THEN phase = "quitting"
           ELSE IF mode = "editor" THEN phase = "ignored" ELSE phase \in {"ready", "failed", "closed"}
StartupFinishes == (phase = "loading") ~> Outcome
SplashYields == starting ~> ~starting
McpStartupFinishes == (mcpState \in {"starting", "bound"}) ~> (mcpState \in {"available", "failed", "off"})
============================================================================
