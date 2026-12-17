using System.Runtime.CompilerServices;
using DressUpWFriends.Plugin.Dressing;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using TerraFX.Interop.DirectX;
using KernelTexture = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace DressUpWFriends.Plugin.Interop;

/// <summary>
/// Las tablas de colores que el juego tiene en la tarjeta gráfica para cada material de una prenda.
///
/// Leer: copia la textura a una textura "staging" (memoria que la CPU puede leer), la lee y la libera.
/// Escribir (solo para la mirilla): crea una textura nueva con la función del propio juego y la pone en
/// lugar de la vieja, igual que el resaltado de Glamourer. No pasa por el estado de Glamourer, así que
/// no recarga el material ni hace parpadear la ropa.
/// Todo hay que llamarlo desde el hilo de dibujo (UiBuilder.Draw), igual que hace Glamourer.
/// </summary>
public static unsafe class GameColorTables
{
    private const int MaterialsPerModel = MaterialRow.MaterialsPerItem;

    private static readonly EquipSlot[] HumanSlots =
    [
        EquipSlot.Head, EquipSlot.Body, EquipSlot.Hands, EquipSlot.Legs, EquipSlot.Feet,
        EquipSlot.Ears, EquipSlot.Neck, EquipSlot.Wrists, EquipSlot.RightRing, EquipSlot.LeftRing,
    ];

    /// <summary>Una tabla tal cual está en la GPU: valores Half fila tras fila, sin relleno.</summary>
    public sealed record RawTable(Half[] Data, int Width, int Height);

    /// <summary>
    /// Las tablas de los 10 materiales posibles de la prenda (null donde el material no existe),
    /// o null si el personaje o la prenda no están cargados.
    /// </summary>
    public static ColorTable?[]? Read(nint characterAddress, EquipSlot slot)
    {
        if (!TrySlotTextures(characterAddress, slot, out var textures)) return null;

        var result = new ColorTable?[MaterialsPerModel];
        for (var m = 0; m < MaterialsPerModel; m++)
        {
            var texture = textures[m];
            if (texture == null) continue;
            var raw = ReadTexture(texture);
            if (raw is not null) result[m] = ColorTable.Parse(raw.Data, raw.Width, raw.Height);
        }
        return result;
    }

    /// <summary>La tabla cruda de un material, o null si no existe.</summary>
    public static RawTable? ReadRaw(nint characterAddress, EquipSlot slot, int material)
    {
        if (material is < 0 or >= MaterialsPerModel || !TrySlotTextures(characterAddress, slot, out var textures)) return null;
        var texture = textures[material];
        return texture == null ? null : ReadTexture(texture);
    }

    /// <summary>
    /// Pone una tabla nueva en un material: crea la textura con la función del juego, le copia los datos
    /// y la cambia por la vieja (soltando la vieja). Devuelve false si no se pudo.
    /// </summary>
    public static bool Replace(nint characterAddress, EquipSlot slot, int material, RawTable table)
    {
        if (material is < 0 or >= MaterialsPerModel || !TrySlotTextures(characterAddress, slot, out var textures)) return false;
        var slotPointer = textures.SlotPointer(material);
        if (*slotPointer == null || table.Data.Length < table.Width * 4 * table.Height) return false;

        var size = stackalloc int[2];
        size[0] = table.Width;
        size[1] = table.Height;
        var device = Device.Instance();
        if (device == null) return false;

        // Los mismos parámetros que usan Penumbra y Glamourer para las tablas de colores.
        var fresh = device->CreateTexture2D(size, 1, TextureFormat.R16G16B16A16_FLOAT,
            TextureFlags.TextureNoSwizzle | TextureFlags.Immutable | TextureFlags.Managed, 7);
        if (fresh == null) return false;

        bool ok;
        fixed (Half* data = table.Data)
            ok = fresh->InitializeContents(data);
        if (!ok)
        {
            fresh->DecRef();
            return false;
        }

        var old = *slotPointer;
        *slotPointer = fresh;
        old->DecRef();
        return true;
    }

    /// <summary>Las 10 casillas de textura de la prenda dentro del modelo del personaje.</summary>
    private readonly struct SlotTextures(KernelTexture** first)
    {
        public KernelTexture* this[int material] => first[material];
        public KernelTexture** SlotPointer(int material) => first + material;
    }

    private static bool TrySlotTextures(nint characterAddress, EquipSlot slot, out SlotTextures textures)
    {
        textures = default;
        if (characterAddress == 0) return false;
        var character = (Character*)characterAddress;

        DrawObject* drawObject;
        int slotIndex;
        switch (slot)
        {
            case EquipSlot.MainHand:
                drawObject = character->DrawData.WeaponData[0].DrawData.DrawObject;
                slotIndex = 0;
                break;
            case EquipSlot.OffHand:
                drawObject = character->DrawData.WeaponData[1].DrawData.DrawObject;
                slotIndex = 0;
                break;
            default:
                drawObject = ((GameObject*)character)->DrawObject;
                slotIndex = Array.IndexOf(HumanSlots, slot);
                break;
        }

        if (drawObject == null || slotIndex < 0
            || ((SceneObject*)drawObject)->GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase)
            return false;

        var model = (CharacterBase*)drawObject;
        if (slotIndex >= model->SlotCount) return false;
        var span = model->ColorTableTexturesSpan;
        if (span.Length < (slotIndex + 1) * MaterialsPerModel) return false;

        textures = new SlotTextures((KernelTexture**)Unsafe.AsPointer(ref span[slotIndex * MaterialsPerModel]));
        return true;
    }

    private static RawTable? ReadTexture(KernelTexture* texture)
    {
        var gpuTexture = (ID3D11Texture2D*)texture->D3D11Texture2D;
        if (gpuTexture == null) return null;

        D3D11_TEXTURE2D_DESC desc;
        gpuTexture->GetDesc(&desc);
        if (desc.Format != TerraFX.Interop.DirectX.DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT
            || desc.Width > 64 || desc.Height > 64) // una tabla de colores es diminuta; otra cosa no es para nosotros
            return null;

        ID3D11Device* device = null;
        ID3D11DeviceContext* context = null;
        ID3D11Texture2D* staging = null;
        try
        {
            gpuTexture->GetDevice(&device);
            if (device == null) return null;
            device->GetImmediateContext(&context);
            if (context == null) return null;

            var stagingDesc = desc;
            stagingDesc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
            stagingDesc.BindFlags = 0;
            stagingDesc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
            stagingDesc.MiscFlags = 0;
            if (device->CreateTexture2D(&stagingDesc, null, &staging).FAILED || staging == null) return null;

            context->CopyResource((ID3D11Resource*)staging, (ID3D11Resource*)gpuTexture);

            D3D11_MAPPED_SUBRESOURCE map;
            if (context->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &map).FAILED) return null;
            try
            {
                var width = (int)desc.Width;
                var height = (int)desc.Height;
                var stride = width * 4; // 4 canales por píxel
                var data = new Half[stride * height];
                for (var y = 0; y < height; y++)
                    new ReadOnlySpan<Half>((byte*)map.pData + y * map.RowPitch, stride).CopyTo(data.AsSpan(y * stride));
                return new RawTable(data, width, height);
            }
            finally
            {
                context->Unmap((ID3D11Resource*)staging, 0);
            }
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (staging != null) staging->Release();
            if (context != null) context->Release();
            if (device != null) device->Release();
        }
    }
}
