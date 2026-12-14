using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace RiskOfMagic.Player
{
    /// <summary>
    /// Owner-simulated CharacterController movement (pair with OwnerNetworkTransform).
    /// Sprint is a toggle cancelled when not moving forward, Risk of Rain style.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerMotor : NetworkBehaviour
    {
        [SerializeField] private MovementConfig config;
        [SerializeField] private PlayerInputHandler input;

        private CharacterController controller;
        private NetworkTransform networkTransform;
        private Vector3 velocity;
        private Vector3 externalVelocity;
        private Vector3 windVelocity;
        private float lastGroundedTime = float.NegativeInfinity;
        private float lastJumpPressedTime = float.NegativeInfinity;
        private int jumpsUsed;
        private Vector3 dashVelocity;
        private float dashEndTime = float.NegativeInfinity;
        private bool dashIgnoresGravity;
        private bool warnedMissingConfig;
        // Moving ground (FloatingRock): the player keeps its spot on it from one frame to the next.
        private Transform platform;
        private Vector3 platformLocalPoint;
        private float platformYaw;

        public event Action Jumped;
        public event Action Landed;
        /// <summary>Downward speed (m/s, positive) when the last landing happened.</summary>
        public float LastLandingSpeed { get; private set; }

        public MovementConfig Config => config;
        public bool ControlEnabled { get; set; } = true;
        public bool IsGrounded { get; private set; }
        /// <summary>Standing on ground steeper than MovementConfig.maxGroundAngle: sliding down, no ground jump.</summary>
        public bool IsSliding { get; private set; }
        public bool IsSprinting { get; private set; }
        public bool IsDashing => Time.time < dashEndTime;
        public Vector3 Velocity => velocity + externalVelocity + windVelocity;
        /// <summary>Multiplicative modifier for buffs, items, skills.</summary>
        public float SpeedMultiplier { get; set; } = 1f;
        /// <summary>Added to the sprint multiplier (items).</summary>
        public float SprintBonus { get; set; }
        /// <summary>Added to MovementConfig.maxJumps (items).</summary>
        public int ExtraJumps { get; set; }

        public void SetConfig(MovementConfig newConfig) => config = newConfig;

        public void AddImpulse(Vector3 impulse) => externalVelocity += impulse;

        public void SetVerticalVelocity(float value) => velocity.y = value;

        public void CancelSprint() => IsSprinting = false;

        /// <summary>Overrides movement with a fixed velocity for a duration (rolls, charges).</summary>
        public void Dash(Vector3 dashVelocityValue, float duration, bool ignoreGravity)
        {
            dashVelocity = dashVelocityValue;
            dashEndTime = Time.time + duration;
            dashIgnoresGravity = ignoreGravity;
            velocity.y = dashVelocityValue.y;
        }

        public bool IsHovering => Time.time < hoverEndTime;
        private float hoverEndTime = float.NegativeInfinity;
        private float hoverClimbSpeed;

        /// <summary>Owner: no gravity for <paramref name="duration"/> seconds, the altitude is kept (Envol de corbeaux).</summary>
        /// <param name="climbSpeed">Holding Jump while hovering rises at this speed (m/s); 0 = no climb.</param>
        public void Hover(float duration, float liftVelocity = 0f, float climbSpeed = 0f)
        {
            hoverEndTime = Time.time + duration;
            hoverClimbSpeed = climbSpeed;
            velocity.y = Mathf.Max(velocity.y, liftVelocity);
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            controller.enabled = false;
            if (networkTransform != null && IsSpawned && networkTransform.CanCommitToTransform)
                networkTransform.Teleport(position, rotation, transform.localScale);
            else
                transform.SetPositionAndRotation(position, rotation);
            controller.enabled = true;
            velocity = Vector3.zero;
            externalVelocity = Vector3.zero;
            windVelocity = Vector3.zero;
            platform = null;
        }

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            networkTransform = GetComponent<NetworkTransform>();
            if (input == null)
                input = GetComponent<PlayerInputHandler>();
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner)
                return;
            if (config == null)
            {
                if (!warnedMissingConfig)
                    Debug.LogError($"[PlayerMotor] No MovementConfig on {name} (character not applied? check Resources/GameCatalog).", this);
                warnedMissingConfig = true;
                return;
            }
            Tick(Time.deltaTime);
        }

        private void Tick(float dt)
        {
            Vector2 moveInput = ControlEnabled ? input.Move : Vector2.zero;
            bool jumpPressed = ControlEnabled && input.JumpPressed;

            if (ControlEnabled && input.SprintPressed)
                IsSprinting = !IsSprinting;
            if (moveInput.y <= config.sprintForwardThreshold)
                IsSprinting = false;

            CarryOnPlatform();

            bool wasGrounded = IsGrounded;
            bool wasSliding = IsSliding;
            // Touching only ground steeper than maxGroundAngle: not grounded, slides down (no climbing by jump spam).
            IsSliding = controller.isGrounded && groundNormal != Vector3.zero && groundNormal.y <Mathf.Cos(config.maxGroundAngle * Mathf.Deg2Rad);
            IsGrounded = controller.isGrounded && !IsSliding;
            if (IsGrounded && !wasGrounded)
            {
                LastLandingSpeed = wasSliding ? 0f : Mathf.Max(0f, -velocity.y); // the end of a slide is no fall
                Landed?.Invoke();
            }

            // Horizontal
            float speed = config.walkSpeed * SpeedMultiplier * (IsSprinting ? config.sprintMultiplier + SprintBonus : 1f);
            Vector3 wish = transform.right * moveInput.x + transform.forward * moveInput.y;
            wish = Vector3.ClampMagnitude(wish, 1f) * speed;
            Vector3 horizontal = new(velocity.x, 0f, velocity.z);
            float acceleration = IsGrounded ? config.groundAcceleration : config.airAcceleration;
            horizontal = Vector3.MoveTowards(horizontal, wish, acceleration * dt);
            Vector3 downhill = Vector3.zero;
            if (IsSliding)
            {
                downhill = new Vector3(groundNormal.x, 0f, groundNormal.z).normalized;
                float uphill = Vector3.Dot(horizontal, downhill);
                if (uphill < 0f)
                    horizontal -= downhill * uphill; // no progress up the slope
                horizontal += downhill * (config.slideAcceleration * dt);
                horizontal = Vector3.ClampMagnitude(horizontal, Mathf.Max(speed, config.maxSlideSpeed));
            }

            // Vertical
            if (IsGrounded && velocity.y <= 0f)
            {
                velocity.y = -config.groundStickForce;
                lastGroundedTime = Time.time;
                jumpsUsed = 0;
            }
            else if (jumpsUsed == 0 && Time.time - lastGroundedTime > config.coyoteTime)
            {
                jumpsUsed = 1; // walked off a ledge: the ground jump is lost
            }

            if (jumpPressed)
                lastJumpPressedTime = Time.time;

            bool climbing = IsHovering && hoverClimbSpeed > 0f && ControlEnabled && input.JumpHeld;
            if (!climbing && Time.time - lastJumpPressedTime <= config.jumpBufferTime && jumpsUsed < config.maxJumps + ExtraJumps)
            {
                velocity.y = Mathf.Sqrt(2f * config.gravity * config.jumpHeight);
                jumpsUsed++;
                lastJumpPressedTime = float.NegativeInfinity;
                lastGroundedTime = float.NegativeInfinity;
                Jumped?.Invoke();
            }

            if (climbing)
                velocity.y = Mathf.MoveTowards(velocity.y, hoverClimbSpeed, config.gravity * dt); // Jump held: rises
            else if (IsHovering)
                velocity.y = Mathf.MoveTowards(velocity.y, 0f, config.gravity * 0.5f * dt); // floats: rises a little, then holds
            else if (IsSliding && velocity.y <= 0f)
                velocity.y = Mathf.MoveTowards(velocity.y, -config.maxSlideSpeed, config.gravity * dt);
            else
                velocity.y = Mathf.Max(velocity.y - config.gravity * dt, -config.maxFallSpeed);
            velocity.x = horizontal.x;
            velocity.z = horizontal.z;

            externalVelocity = Vector3.MoveTowards(externalVelocity, Vector3.zero, config.externalDrag * dt * Mathf.Max(1f, externalVelocity.magnitude));

            if (IsDashing)
            {
                velocity.x = dashVelocity.x;
                velocity.z = dashVelocity.z;
                if (dashIgnoresGravity)
                    velocity.y = dashVelocity.y;
            }

            // Map wind gusts (WindGustZone): a drift that follows the gust, cancelled by obstacles upwind.
            windVelocity = Vector3.MoveTowards(windVelocity, RiskOfMagic.Maps.WindGustZone.VelocityAt(transform.position, IsGrounded),
                RiskOfMagic.Maps.WindGustZone.Acceleration * dt);

            groundHit = null;
            groundNormal = Vector3.zero;
            CollisionFlags flags = controller.Move((velocity + externalVelocity + windVelocity) * dt);
            if ((flags & CollisionFlags.Above) != 0 && velocity.y > 0f)
                velocity.y = 0f;
            RememberPlatform((flags & CollisionFlags.Below) != 0 ? groundHit : null);
        }

        private Collider groundHit;
        /// <summary>Most upward normal touched during the last move (zero = none).</summary>
        private Vector3 groundNormal = Vector3.up;

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.normal.y > 0.5f)
                groundHit = hit.collider;
            if (hit.normal.y > groundNormal.y) // walls and ceilings never win over a floor touched in the same move
                groundNormal = hit.normal;
        }

        /// <summary>Keeps the point of the moving rock under the player (and its turn) for the next frame.</summary>
        private void RememberPlatform(Collider ground)
        {
            var rock = ground != null ? ground.GetComponentInParent<RiskOfMagic.Maps.FloatingRock>() : null;
            platform = rock != null ? rock.transform : null;
            if (platform == null)
                return;
            platformLocalPoint = platform.InverseTransformPoint(transform.position);
            platformYaw = platform.eulerAngles.y;
        }

        /// <summary>Moves the player with the rock it stood on last frame (position and yaw).</summary>
        private void CarryOnPlatform()
        {
            if (platform == null)
                return;
            if (!platform.gameObject.activeInHierarchy)
            {
                platform = null;
                return;
            }
            Vector3 delta = platform.TransformPoint(platformLocalPoint) - transform.position;
            float turn = Mathf.DeltaAngle(platformYaw, platform.eulerAngles.y);
            if (Mathf.Abs(turn) > 0.001f)
                transform.Rotate(0f, turn, 0f, Space.World);
            if (delta.sqrMagnitude > 0.000001f && delta.sqrMagnitude < 4f)
                controller.Move(delta);
        }
    }
}
