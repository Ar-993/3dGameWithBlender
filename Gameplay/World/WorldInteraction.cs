using _3DLight.Interaction;
using _3DLight.Npcs;
using Camera;
using Items;
using Levels.Doors;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace _3DLight.Gameplay.World
{   
    internal class WorldInteraction(Level level, Player player, FirstPersonCamera camera, AudioSystem? audio)
    {
        public ItemInteraction Items = new ItemInteraction(player.Definition.Interaction);
        public InteractionSystem Interactions = new InteractionSystem(level.IsInteractionVisible);
        public DialogueSession Dialogue { get; } = new();
        private CapsuleShape[] doorOccupants = [];
        public void SynchronizeInteraction(bool interactDown) => Items.SuppressInput(interactDown);
        public void SelectSlot(GameplayInputFrame input)
        {
            if (!input.SuppressInteraction && !player.IsDead && input.SelectedSlot >= 0)
                Items.SelectSlot(input.SelectedSlot);
        }
        public void UpdateDialogue(float seconds, GameplayInputFrame input)
        {
            Items.SuppressInput(input.InteractDown);
            Dialogue.Update(seconds, input.InteractPressed, input.CloseDialoguePressed);
            if (input.InteractPressed && Dialogue.IsOpen)
                audio?.Play("dialogue");
        }
        public void UpdateWorldInteraction(GameplayInputFrame input, IEnumerable<IInteractable> npcTalkTargets)
        {
            Interactions.Update(level.Interactables.Concat(npcTalkTargets), camera.Position, camera.Forward,
                input.InteractPressed, !input.SuppressInteraction && !player.IsDead);
            if (input.InteractPressed && Interactions.Target is LevelDoor)
                audio?.Play("door");
            if (Dialogue.IsOpen)
            {
                audio?.Play("dialogue");
                Items.SuppressInput(input.InteractDown);
            }
        }
        public void UpdateItems(float seconds, GameplayInputFrame input)
        {
            // Маршрутизация одной кнопки: мировое действие не должно одновременно подбирать предмет.
            if (input.SuppressInteraction || Interactions.Target is not null)
                Items.SuppressInput(input.InteractDown);

            WorldItem? previousItem = Items.HeldItem;

            Items.Update(
                level,
                seconds,
                player.Position,
                camera.Position,
                camera.Forward,
                eDown: input.InteractDown,
                canInteract: !player.IsDead,
                selectedSlot: input.SelectedSlot,
                dropPressed: input.DropPressed);

            if (input.InteractPressed && Items.HeldItem is { } pickedUp && pickedUp != previousItem)
                audio?.Play("pickup");
        }
        public void UpdateDoors(float seconds,
    CapsuleShape playerCapsule,
    CapsuleShape skeletonCapsule,
    ReadOnlySpan<CapsuleShape> npcCapsules)
        {
            int occupantCount = 2 + npcCapsules.Length;
            if (doorOccupants.Length != occupantCount)
                doorOccupants = new CapsuleShape[occupantCount];

            doorOccupants[0] = playerCapsule;
            doorOccupants[1] = skeletonCapsule;
            npcCapsules.CopyTo(doorOccupants.AsSpan(2));
            level.UpdateDoors(seconds, doorOccupants);
        }
    }
}
