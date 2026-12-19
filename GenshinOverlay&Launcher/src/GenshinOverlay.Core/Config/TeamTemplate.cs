using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Config;

public sealed class TeamTemplate
{
    public const int SlotCount = 4;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Team";
    public string?[] SlotCharacterIds { get; set; } = new string?[SlotCount];

    public string? GetSlot(PartySlotIndex slot)
    {
        var idx = ToArrayIndex(slot);
        return idx < SlotCharacterIds.Length ? SlotCharacterIds[idx] : null;
    }

    public void SetSlot(PartySlotIndex slot, string? characterId)
    {
        Normalize();
        var idx = ToArrayIndex(slot);
        SlotCharacterIds[idx] = string.IsNullOrWhiteSpace(characterId) ? null : characterId.Trim();
    }

    public int AssignedSlotCount()
    {
        Normalize();
        var count = 0;
        for (var i = 0; i < SlotCount; i++)
        {
            if (SlotCharacterIds[i] is not null)
            {
                count++;
            }
        }

        return count;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = Guid.NewGuid().ToString("N");
        }

        Name = string.IsNullOrWhiteSpace(Name) ? "New Team" : Name.Trim();

        var fixedSlots = new string?[SlotCount];
        if (SlotCharacterIds is not null)
        {
            for (var i = 0; i < Math.Min(SlotCount, SlotCharacterIds.Length); i++)
            {
                var id = SlotCharacterIds[i];
                fixedSlots[i] = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
            }
        }

        SlotCharacterIds = fixedSlots;
    }

    public TeamTemplate Clone(string? newId = null, string? newName = null)
    {
        Normalize();
        return new TeamTemplate
        {
            Id = newId ?? Id,
            Name = newName ?? Name,
            SlotCharacterIds = (string?[])SlotCharacterIds.Clone()
        };
    }

    private static int ToArrayIndex(PartySlotIndex slot) => (int)slot - 1;
}
