#region

using CS2DemoKit.Parser.Entities;
using CS2DemoKit.Parser.EntityTracking;

#endregion

namespace CS2DemoKit.Parser.Tests.EntityTracking;

/// <summary>
///     The <c>fixed8</c> encoder that demos recorded since the CS2 update of November 2026 put on every
///     8-bit field. It is eight raw bits. Read as a varint, a value of 128 or more took 16 bits and
///     misaligned the rest of the packet, so every entity after it decoded as garbage. Hand-built
///     bytes, no demo.
///     <para>
///         <see cref="BitBuffer" /> is a ref struct, so each test decodes into locals first and
///         asserts after.
///     </para>
/// </summary>
[Category("Unit")]
public class FieldDecoderFixed8Tests
{
    // 128 and up are the values a varint read would have taken two bytes for.
    private static readonly byte[] Raw = [0, 1, 2, 127, 128, 200, 255];

    private static RuntimeField Field(string name, string type, string? encoder) =>
        new(name, type, encoder, 0, null, null, 0, null, 0, [], [], null);

    private static int[] DecodeInt(RuntimeField field, byte[] data, out int tellBits)
    {
        IntDecoder decoder = FieldDecoderFactory.TryCreateInt(field)
                             ?? throw new InvalidOperationException("no int-lane decoder");
        int[] values = new int[data.Length];
        BitBuffer b = new(data);
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = decoder(ref b);
        }

        tellBits = b.TellBits;
        return values;
    }

    private static object?[] DecodeBoxed(RuntimeField field, byte[] data, out int tellBits)
    {
        FieldDecoder decoder = FieldDecoderFactory.Create(field);
        object?[] values = new object?[data.Length];
        BitBuffer b = new(data);
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = decoder(ref b);
        }

        tellBits = b.TellBits;
        return values;
    }

    [Test]
    public async Task UInt8_ReadsEightRawBits_OnBothLanes()
    {
        RuntimeField field = Field("m_nRootBoneOffsetResetSerialNumber", "uint8", "fixed8");

        int[] typed = DecodeInt(field, Raw, out int typedBits);
        object?[] boxed = DecodeBoxed(field, Raw, out int boxedBits);

        await Assert.That(typed).IsEquivalentTo(Raw.Select(v => (int)v).ToArray());
        await Assert.That(boxed.Select(v => (byte)v!).ToArray()).IsEquivalentTo(Raw);
        await Assert.That(typedBits).IsEqualTo(Raw.Length * 8);
        await Assert.That(boxedBits).IsEqualTo(Raw.Length * 8);
    }

    [Test]
    public async Task Int8_ReadsTwosComplement_OnBothLanes()
    {
        RuntimeField field = Field("m_nIdealMotionType", "int8", "fixed8");
        int[] expected = Raw.Select(v => (int)(sbyte)v).ToArray();

        int[] typed = DecodeInt(field, Raw, out int typedBits);
        object?[] boxed = DecodeBoxed(field, Raw, out int boxedBits);

        await Assert.That(typed).IsEquivalentTo(expected);
        await Assert.That(boxed.Select(v => (int)(sbyte)v!).ToArray()).IsEquivalentTo(expected);
        await Assert.That(typedBits).IsEqualTo(Raw.Length * 8);
        await Assert.That(boxedBits).IsEqualTo(Raw.Length * 8);
    }

    /// <summary>The 8-bit enums keep the lane and CLR type the varint fallback gave them.</summary>
    [Test]
    [Arguments("m_MoveType", "MoveType_t")]
    [Arguments("m_nRenderMode", "RenderMode_t")]
    [Arguments("m_iStartAttachment", "AttachmentHandle_t")]
    public async Task Enum_ReadsEightRawBits_OnBothLanes(string name, string type)
    {
        RuntimeField field = Field(name, type, "fixed8");

        int[] typed = DecodeInt(field, Raw, out int typedBits);
        object?[] boxed = DecodeBoxed(field, Raw, out int boxedBits);

        await Assert.That(typed).IsEquivalentTo(Raw.Select(v => (int)v).ToArray());
        await Assert.That(boxed.Select(v => (ulong)v!).ToArray()).IsEquivalentTo(Raw.Select(v => (ulong)v).ToArray());
        await Assert.That(typedBits).IsEqualTo(Raw.Length * 8);
        await Assert.That(boxedBits).IsEqualTo(Raw.Length * 8);
    }

    /// <summary>A type the factory does not name and that is not enum-like takes the wide lane.</summary>
    [Test]
    public async Task UnnamedAlias_ReadsEightRawBits_OnBothLanes()
    {
        RuntimeField field = Field("m_hSequence", "HSequence", "fixed8");

        UInt64Decoder decoder = FieldDecoderFactory.TryCreateUInt64(field)
                                ?? throw new InvalidOperationException("no long-lane decoder");
        ulong[] typed = new ulong[Raw.Length];
        BitBuffer b = new(Raw);
        for (int i = 0; i < typed.Length; i++)
        {
            typed[i] = decoder(ref b);
        }

        int typedBits = b.TellBits;
        object?[] boxed = DecodeBoxed(field, Raw, out int boxedBits);

        ulong[] expected = Raw.Select(v => (ulong)v).ToArray();
        await Assert.That(typed).IsEquivalentTo(expected);
        await Assert.That(boxed.Select(v => (ulong)v!).ToArray()).IsEquivalentTo(expected);
        await Assert.That(typedBits).IsEqualTo(Raw.Length * 8);
        await Assert.That(boxedBits).IsEqualTo(Raw.Length * 8);
    }

    /// <summary>
    ///     No demo puts fixed8 on a type with its own wire shape. If one did, every lane would keep
    ///     that type's decoder rather than the boxed path reading eight bits and the typed lane not.
    /// </summary>
    [Test]
    public async Task Bool_KeepsOneBitRead_OnBothLanes()
    {
        RuntimeField field = Field("m_bFoo", "bool", "fixed8");
        byte[] data = [0b01];

        IntDecoder typed = FieldDecoderFactory.TryCreateInt(field)!;
        BitBuffer t = new(data);
        int typedValue = typed(ref t);
        int typedBits = t.TellBits;
        object?[] boxed = DecodeBoxed(field, data, out int boxedBits);

        await Assert.That(typedValue).IsEqualTo(1);
        await Assert.That(typedBits).IsEqualTo(1);
        await Assert.That(boxed[0]).IsEqualTo(true);
        await Assert.That(boxedBits).IsEqualTo(1);
    }

    [Test]
    public async Task CharString_KeepsStringRead()
    {
        RuntimeField field = Field("m_szLastPlaceName", "char", "fixed8");
        byte[] data = [(byte)'A', (byte)'B', 0];

        FieldDecoder decoder = FieldDecoderFactory.Create(field);
        BitBuffer b = new(data);
        object? value = decoder(ref b);
        int bits = b.TellBits;

        await Assert.That(value).IsEqualTo("AB");
        await Assert.That(bits).IsEqualTo(data.Length * 8);
    }

    [Test]
    public async Task Float_KeepsThirtyTwoBitRead_OnBothLanes()
    {
        RuntimeField field = Field("m_flFoo", "float32", "fixed8");
        byte[] data = BitConverter.GetBytes(1.5f);

        FloatDecoder typed = FieldDecoderFactory.TryCreateFloat(field)!;
        BitBuffer t = new(data);
        float typedValue = typed(ref t);
        int typedBits = t.TellBits;
        FieldDecoder boxed = FieldDecoderFactory.Create(field);
        BitBuffer o = new(data);
        object? boxedValue = boxed(ref o);
        int boxedBits = o.TellBits;

        await Assert.That(typedValue).IsEqualTo(1.5f);
        await Assert.That(typedBits).IsEqualTo(32);
        await Assert.That(boxedValue).IsEqualTo(1.5f);
        await Assert.That(boxedBits).IsEqualTo(32);
    }

    /// <summary>Control: an 8-bit field from an older demo, with no encoder, is still a varint.</summary>
    [Test]
    public async Task UInt8_WithoutEncoder_StaysVarint()
    {
        RuntimeField field = Field("m_nRootBoneOffsetResetSerialNumber", "uint8", null);
        byte[] data = [0x80 | 0x48, 0x01]; // varint 200

        IntDecoder decoder = FieldDecoderFactory.TryCreateInt(field)!;
        BitBuffer b = new(data);
        int value = decoder(ref b);
        int bits = b.TellBits;

        await Assert.That(value).IsEqualTo(200);
        await Assert.That(bits).IsEqualTo(16);
    }
}
