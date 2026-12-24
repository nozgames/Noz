//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The ragdoll solver's tuning (RagdollSim). A plain struct passed by reference to every step, so
//  a caller keeps as many as it likes (a game's live-tuned one, an editor's preview). Make one
//  with `new RagdollSettings()` (or Default), not `default`: the field defaults are the
//  constructor's.
//

namespace NoZ;

public struct RagdollSettings
{
    public float StepSeconds = 1f / 90f;
    public int MaxSteps = 4;                    // a frame's at most (a hitch drops time rather than spiral)
    public int Iterations = 6;
    public float Gravity = 9.81f * 1.5f;        // m/s^2; a little heavy: bodies read floaty at 1 g
    public float Damping = 0.012f;              // velocity lost a step
    public float MaxSpeed = 16f;                // m/s
    public float Friction = 0.8f;               // Coulomb: tangential speed lost per unit of push into a surface (the sweep's and the contact plane's)
    public float StaticSlide = 0.25f;           // m/s: slower than this on a contact stops
    public float Restitution = 0.08f;
    public float BounceSpeed = 0.5f;            // m/s into a surface: slower hits don't bounce (a resting part would hop)
    public float ContactSkin = 0.01f;           // m: a part touching last step still touches while its surface is this close (no sweep hits a part resting on it)
    public float SleepSpeed = 0.15f;            // m/s: the body's speed (mass-weighted RMS) under which it may sleep
    public float SleepPartSpeed = 1f;           // m/s: and no part faster than this
    public int SleepSteps = 15;                 // that long (and touching something), it sleeps
    public float SupportCheckSeconds = 0.25f;   // asleep: its contacts are probed this often; one gone wakes it (0: never)
    public float JointStiffness = 0.8f;         // share of a limit's violation fixed an iteration
    public float TwistStiffness = 0.5f;
    public float HingeSlackDegrees = 20f;       // a hinge child may lean this far off its plane (no twist to fix a capture's)
    public bool SelfCollision = true;           // keep capsules that aren't parent and child apart (RagdollRig.Pairs)
    public float PairStiffness = 0.5f;          // self collision
    public bool ContactPlanes = true;           // the last step's contacts as planes the constraint solve keeps to
    public float GroundDamping = 0.25f;         // a step, times the share of mass touching something: each part's speed relative to the whole lost (0: off)
    public bool EnergyGuard = true;             // a step never gains energy: what the solve adds comes off the parts' speeds (no pumps, no flings)
    public bool CarryTwist = true;              // two-particle bodies carry their twist step to step (off: they keep the capture's)
    public int SpreadPoints = 3;                // a hit's impulse (ImpulseAt) over this many nearest particles (1..4)
    public float HitWindow = 0.15f;             // s: hits this soon before the killing one push with it (RagdollImpacts.Push), and blasts this soon before the death
    public float HitKeep = 0.5f;                // s: the newest hit this soon before the death is the killing one

    public RagdollSettings()
    {
    }

    public static RagdollSettings Default => new();
}
