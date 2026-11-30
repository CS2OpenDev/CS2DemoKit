#region

using System.Buffers.Binary;
using System.Numerics;
using CS2DemoKit.Parser.Entities;

#endregion

namespace CS2DemoKit.Parser.EntityTracking;

/// <summary>
///     Factory: given a <see cref="RuntimeField" />, returns a <see cref="FieldDecoder" />
///     that reads the correct number of bits and returns the decoded value.
///     Adapted from demofile-net's FieldDecode.cs (MIT).
/// </summary>
internal static class FieldDecoderFactory
{
    /// <summary>Returns a <see cref="FieldDecoder" /> matching the field's encoding metadata.</summary>
    public static FieldDecoder Create(RuntimeField field)
    {
        FieldEncodingInfo enc = ResolveEncoding(field);
        return Fixed8(field, enc) ?? TryCreateKnown(field, enc) ?? Fallback(field, enc);
    }

    /// <summary>
    ///     The <c>fixed8</c> encoder: exactly eight raw bits, not a varint. Demos recorded since the
    ///     CS2 update of November 2026 put it on every 8-bit field (<c>uint8</c>, <c>int8</c>, the
    ///     8-bit enums such as <c>MoveType_t</c>, and arrays and vectors of them). Read as a varint,
    ///     any value of 128 or more took 16 bits and misaligned the rest of the packet. The value keeps
    ///     the CLR type the varint path produced for the same type name, so readers see no change.
    /// </summary>
    private static FieldDecoder? Fixed8(RuntimeField field, FieldEncodingInfo enc)
    {
        string type = StripTemplateArgs(field.TypeName);
        if (!IsFixed8(field, enc, type))
        {
            return null;
        }

        return type switch
        {
            "uint8" or "byte" => static (ref b) => b.ReadByte(),
            "int8" or "sbyte" => static (ref b) => (sbyte)b.ReadByte(),

            // Enums and other 8-bit aliases went through Fallback, which returns ulong.
            _ => static (ref b) => (ulong)b.ReadByte()
        };
    }

    /// <summary>
    ///     Whether a field takes the eight-bit read: it carries <c>fixed8</c> and is either a named
    ///     8-bit integer or a type the factory does not name (enums and aliases, which fall back to a
    ///     varint). A type with its own wire shape, such as <c>bool</c>, a <c>char</c> string, a float
    ///     or a wider integer, keeps its decoder; no demo puts <c>fixed8</c> on one, and every lane
    ///     applies this same rule so they cannot disagree on the bits a field takes.
    /// </summary>
    private static bool IsFixed8(RuntimeField field, FieldEncodingInfo enc, string type) =>
        enc.VarEncoder == "fixed8"
        && (type is "uint8" or "byte" or "int8" or "sbyte" || TryCreateKnown(field, enc) is null);

    /// <summary>
    ///     The field's encoding metadata, with the serializer overrides the proto does not carry
    ///     filled in by field name.
    /// </summary>
    /// <remarks>
    ///     Some fields are marked with an <c>MNetworkSerializer</c> attribute in the C++ schema that
    ///     the flattened-serializer proto never sends, so <c>var_encoder_sym</c> arrives unset and
    ///     the override has to be applied by name. demofile-net's codegen does the same through
    ///     custom decoder methods on the schema class. A proto-declared encoder always wins: the
    ///     table only fills a null one.
    ///     <list type="bullet">
    ///         <item>
    ///             <c>m_flSimulationTime</c> / <c>m_flAnimTime</c> → <c>simtime</c>
    ///             (<c>simulationTimeSerializer</c> / <c>animTimeSerializer</c>): an unsigned tick
    ///             count, not a float.
    ///         </item>
    ///         <item>
    ///             <c>m_iClip1</c> → <c>minusone</c>: the wire carries clip + 1 as an unsigned
    ///             varint, so the no-magazine sentinel -1 travels as 0. The CS2OpenDev.Sdk metadata
    ///             for <c>CBasePlayerWeapon.Clip1</c> names the encoder, and the decode checks out on
    ///             the demos: every knife, grenade and C4 reads -1 on every read, and every firearm's
    ///             maximum is its magazine size (Galil 35, AK-47 30, Deagle 7, Negev 150). Read as
    ///             zigzag, the same bytes alternate in sign and come out one high in magnitude.
    ///         </item>
    ///         <item>
    ///             <c>m_iClip2</c> → <c>minusone</c>: the same serializer on the secondary clip
    ///             (the engine schema lists it with <c>MNetworkUserGroup=LocalWeaponExclusive</c>).
    ///             No CS2 weapon has a secondary clip, so every read on the demos is raw 0, which
    ///             is -1 here and was 0 as zigzag.
    ///         </item>
    ///     </list>
    ///     The engine marks one more field <c>minusone</c> that this table leaves out:
    ///     <c>m_hSequence</c> (<c>HSequence</c>), which goes through the unsigned fallback and so
    ///     reads one high. Nothing in the library reads it.
    /// </remarks>
    private static FieldEncodingInfo ResolveEncoding(RuntimeField field)
    {
        FieldEncodingInfo enc = FieldEncodingInfo.From(field);
        if (enc.VarEncoder is not null)
        {
            return enc;
        }

        return field.Name switch
        {
            "m_flSimulationTime" or "m_flAnimTime" => enc with
            {
                VarEncoder = "simtime"
            },
            "m_iClip1" or "m_iClip2" => enc with
            {
                VarEncoder = "minusone"
            },
            _ => enc
        };
    }

    /// <summary>The decoder for a type the factory names, or null for one it does not.</summary>
    private static FieldDecoder? TryCreateKnown(RuntimeField field, FieldEncodingInfo enc)
    {
        string type = StripTemplateArgs(field.TypeName);

        return type switch
        {
            "bool" => Bool(enc),
            "uint8" or "byte" => UInt8(enc),
            "uint16" or "ushort" => UInt16(enc),
            "uint32" or "uint" or "CEntityIndex"
                or "CUtlStringToken"
                or "CPlayerSlot" => UInt32(enc),
            "uint64" or "ulong" => UInt64(enc),
            "int8" or "sbyte" => Int8(enc),
            "int16" or "short" => Int16(enc),
            "int32" or "int" => Int32(enc),
            "int64" or "long" => Int64(enc),
            "float32" or "float" or "float64" => Float(enc),
            "Vector" or "VectorWS" => Vec3(enc),
            "Vector2D" => Vec2(enc),
            "Vector4D" => Vec4(enc),
            "QAngle" => QAngle(enc),
            "CHandle" or "CStrongHandle" or "CEntityHandle" => UInt64Raw(),
            // CGlobalSymbol is an interned-string symbol decoded as a length-prefixed UTF-8 string
            // (dfn's CreateDecoder_CGlobalSymbol → ReadStringUtf8), NOT a uint32 hash like
            // CUtlStringToken. Mis-mapping it to UInt32 read 8 bits where the wire carried a full
            // string, mis-aligning the rest of the entity (e.g. m_vecSecondarySkeletonSlotIDs[] on
            // AnimGraph2-era pawns).
            "CUtlSymbolLarge" or "CUtlString" or "char" or "string" or "CGlobalSymbol" => Str(enc),
            // CUtlBinaryBlock (e.g. AnimGraph2SerializedPoseRecipeSlot_t.m_topology): a
            // length-prefixed opaque blob — UVarInt32 byte-count, then that many raw bytes.
            // The generic fallback read only the length varint and left the blob body in the
            // stream, mis-aligning the rest of the packet (root cause of entity-decode
            // corruption on AnimGraph2-era demos). Mirrors dfn's CreateDecoder_CUtlBinaryBlock.
            "CUtlBinaryBlock" => CUtlBinaryBlock(),
            "Color" => UInt32Raw(), // RGBA packed
            // GameTime / GameTime_t: raw 32-bit float (DecodeFloatNoscale), NOT simtime.
            // demofile-net's CreateDecoder_GameTime is unconditionally ReadFloat.
            "GameTime" or "GameTime_t" => (ref b) => b.ReadFloat(),
            "GameTick" => UInt32(enc), // uint alias
            "CNetworkedQuantizedFloat" => Float(enc), // Float() routes bc>=32 to raw ReadFloat; see TryCreateFloat comment.
            _ => null
        };
    }

    /// <summary>
    ///     Returns a decoder for the wire bits emitted when a length-1 path lands on a nested-object
    ///     descriptor (Ptr / Vector / PolymorphicPtr). These descriptors used to ship with
    ///     <c>Decoder=null</c>, causing the decode loop to silently consume 0 bits while the wire
    ///     carried 1 bit (Ptr isSet) or a UVarInt32 (Vector resize), cascading into bit-misalignment.
    ///     The returned decoder consumes the bits and returns <c>null</c> — we don't track null/size
    ///     state on <see cref="EntityState" /> today; the priority is consuming the right bits so the
    ///     buffer cursor stays aligned for the rest of the packet.
    /// </summary>
    public static FieldDecoder? CreateLengthOneDecoder(RuntimeField field)
    {
        return field.Shape switch
        {
            FieldShape.Ptr => (ref b) =>
            {
                b.ReadOneBit();
                return null!;
            },
            FieldShape.PolymorphicPtr => (ref b) =>
            {
                b.ReadOneBit(); // isSet
                b.ReadUBitVar(); // child class id (variable bits)
                return null!;
            },
            FieldShape.Vector => (ref b) =>
            {
                b.ReadUVarInt32();
                return null!;
            },
            // FixedArray and PlainStruct should not receive length-1 paths on the wire.
            // Return null so the caller (BuildFieldDescs) can leave the descriptor's Decoder
            // unset; if a length-1 path does arrive, the existing `desc.Decoder is not null`
            // guard in ReadEntityFields will skip it (preserving today's behavior for these
            // unexpected cases rather than silently consuming wrong bits).
            _ => null
        };
    }

    /// <summary>
    ///     Returns a typed <see cref="FloatDecoder" /> for float scalar fields, or <c>null</c>
    ///     if the field type requires the generic <see cref="FieldDecoder" /> path.
    /// </summary>
    public static FloatDecoder? TryCreateFloat(RuntimeField field)
    {
        FieldEncodingInfo enc = ResolveEncoding(field);
        string type = StripTemplateArgs(field.TypeName);
        return type switch
        {
            "float32" or "float" => BuildFloatDecoder(enc),
            // GameTime / GameTime_t in CS2 is wire-encoded as a raw 32-bit float (DecodeFloatNoscale),
            // NOT as simtime. demofile-net's CreateDecoder_GameTime is unconditionally ReadFloat.
            "GameTime" or "GameTime_t" => (ref b) => b.ReadFloat(),
            // CNetworkedQuantizedFloat: BuildFloatDecoder already does the right thing for the
            // schema's bc/encoder combinations — bc in (0, 32) → quantized; bc==0 or bc>=32 →
            // raw 32-bit ReadFloat. Routing bc>=32 directly to BuildQuantizedDecoder used to
            // produce a decoder that consumed 32 bits but always returned 0 (Low=High=0 fell
            // out of ResolveQuantizedEncoding's "out of range" early return). Matches dfn's
            // CreateDecoder_float which delegates bc>=32 to DecodeFloatNoscale.
            "CNetworkedQuantizedFloat" => BuildFloatDecoder(enc),
            _ => null
        };
    }

    /// <summary>
    ///     Returns a typed <see cref="IntDecoder" /> for integer scalar fields, or <c>null</c>
    ///     if the field type requires the generic <see cref="FieldDecoder" /> path.
    /// </summary>
    public static IntDecoder? TryCreateInt(RuntimeField field)
    {
        FieldEncodingInfo enc = ResolveEncoding(field);
        string type = StripTemplateArgs(field.TypeName);
        IntDecoder? varint = type switch
        {
            "bool" => (ref b) => b.ReadOneBit() ? 1 : 0,
            "uint8" or "byte" => (ref b) => (int)b.ReadUVarInt32(),
            "uint16" or "ushort" => (ref b) => (int)b.ReadUVarInt32(),
            "uint32" or "uint" or "CEntityIndex"
                or "CUtlStringToken"
                or "CPlayerSlot" => (ref b) => (int)b.ReadUVarInt32(),
            "int8" or "sbyte" => (ref b) => (sbyte)b.ReadVarInt32(),
            "int16" or "short" => (ref b) => (short)b.ReadVarInt32(),
            "int32" or "int" => enc.VarEncoder == "minusone"
                ? static (ref b) => DecodeMinusOne(ref b)
                : static (ref b) => b.ReadVarInt32(),
            "GameTick" => (ref b) => (int)b.ReadUVarInt32(),
            _ => TryCreateKnown(field, enc) is null && IsEnumLike(field)
                ? static (ref b) => (int)b.ReadUVarInt64()
                : null
        };

        // Same lane, eight raw bits: see Fixed8.
        if (varint is null || !IsFixed8(field, enc, type))
        {
            return varint;
        }

        return type is "int8" or "sbyte"
            ? static (ref b) => (sbyte)b.ReadByte()
            : static (ref b) => b.ReadByte();
    }

    // ── Primitives ────────────────────────────────────────────────────────────

    private static FieldDecoder Bool(FieldEncodingInfo _) => (ref b) => b.ReadOneBit();

    private static FloatDecoder BuildFloatDecoder(FieldEncodingInfo enc)
    {
        switch (enc.VarEncoder)
        {
            case "coord": return (ref b) => b.ReadCoord();
            case "simtime": return (ref b) => DecodeSimTime(ref b);
            case "runetime": return (ref b) => DecodeRuneTime(ref b);
        }

        if (enc.BitCount is > 0 and < 32)
        {
            return BuildQuantizedDecoder(enc);
        }

        return (ref b) => b.ReadFloat();
    }

    /// <summary>
    ///     Builds a quantized-float decoder that mirrors demofile-net's <c>QuantizedFloatEncoding</c>
    ///     (MIT). The wire encoding has up to three "shortcut" bits (<c>RoundDown</c>, <c>RoundUp</c>,
    ///     <c>EncodeZero</c>) read before the value bits — when the corresponding flag fires, the
    ///     decoder returns a sentinel value (<c>Low</c>, <c>High</c>, or <c>0</c>) without consuming
    ///     the <c>BitCount</c> value bits. Without this, fields like <c>m_vecX</c> consume 20 bits
    ///     where the wire actually carries only 1 (the EncodeZero shortcut), cascading into
    ///     bit-misalignment for the remainder of the packet.
    /// </summary>
    private static FloatDecoder BuildQuantizedDecoder(FieldEncodingInfo enc)
    {
        QuantizedFloatEncoding e = ResolveQuantizedEncoding(enc);
        return (ref b) => DecodeQuantized(e, ref b);
    }

    private static float DecodeQuantized(QuantizedFloatEncoding e, ref BitBuffer b)
    {
        if ((e.Flags & QuantizedFlags.RoundDown) != 0 && b.ReadOneBit())
        {
            return e.Low;
        }

        if ((e.Flags & QuantizedFlags.RoundUp) != 0 && b.ReadOneBit())
        {
            return e.High;
        }

        if ((e.Flags & QuantizedFlags.EncodeZero) != 0 && b.ReadOneBit())
        {
            return 0f;
        }

        return e.Low + (e.High - e.Low) * b.ReadUBits(e.BitCount) * e.DecMul;
    }

    private static float DecodeRuneTime(ref BitBuffer b)
    {
        uint bits = b.ReadUBits(4);
        return BitConverter.UInt32BitsToSingle(bits);
    }

    private static float DecodeSimTime(ref BitBuffer b)
    {
        // CS2 runs at 64 ticks/second; simtime stores integer tick count as a varint.
        uint ticks = b.ReadUVarInt32();
        return ticks * (1f / 64f);
    }

    // ── CUtlBinaryBlock ─────────────────────────────────────────────────────────

    /// <summary>
    ///     Decodes a <c>CUtlBinaryBlock</c>: a UVarInt32 byte-count followed by that many raw
    ///     bytes. We don't retain the blob (no consumer needs it today) — the point is to consume
    ///     the exact bits so the buffer cursor stays aligned. Mirrors demofile-net's
    ///     <c>CreateDecoder_CUtlBinaryBlock</c> (read length, skip body).
    /// </summary>
    private static FieldDecoder CUtlBinaryBlock() => (ref b) =>
    {
        uint byteCount = b.ReadUVarInt32();
        for (uint i = 0; i < byteCount; i++)
        {
            b.ReadByte();
        }

        return null!;
    };

    // ── Fallback ──────────────────────────────────────────────────────────────

    private static FieldDecoder Fallback(RuntimeField field, FieldEncodingInfo enc)
    {
        // Field-name heuristic (dfn FallbackDecoder.TryCreateHeuristicDecoder):
        // m_e<Upper>... is conventional CS2 enum naming → ReadUVarInt64.
        if (field.Name.Length > 4
            && field.Name.StartsWith("m_e", StringComparison.Ordinal)
            && char.IsUpper(field.Name[3]))
        {
            return (ref b) => b.ReadUVarInt64();
        }

        if (IsEnumType(field.TypeName))
        {
            return (ref b) => b.ReadUVarInt64();
        }

        // Unknown — match dfn's FallbackDecoder default for unrecognised types: ReadUVarInt64.
        // (Was ReadUVarInt32 — would mis-consume bits for any ≥5-byte varint value.)
        return (ref b) => b.ReadUVarInt64();
    }

    // ── Floats ────────────────────────────────────────────────────────────────

    private static FieldDecoder Float(FieldEncodingInfo enc)
    {
        switch (enc.VarEncoder)
        {
            case "coord": return (ref b) => b.ReadCoord();
            case "simtime": return (ref b) => DecodeSimTime(ref b);
            case "runetime": return (ref b) => DecodeRuneTime(ref b);
        }

        if (enc.BitCount is > 0 and < 32)
        {
            return QuantizedFloat(enc);
        }

        return (ref b) => b.ReadFloat();
    }

    private static FieldDecoder Int16(FieldEncodingInfo _) => (ref b) => (short)b.ReadVarInt32();
    private static FieldDecoder Int32(FieldEncodingInfo enc) => enc.VarEncoder == "minusone"
        ? static (ref b) => DecodeMinusOne(ref b)
        : static (ref b) => b.ReadVarInt32();

    // The minusone serializer: an unsigned varint holding value + 1. The subtraction is on int
    // after the cast, so a raw 0 reads -1 rather than wrapping.
    private static int DecodeMinusOne(ref BitBuffer b) => (int)b.ReadUVarInt32() - 1;

    private static FieldDecoder Int64(FieldEncodingInfo _) => (ref b) =>
    {
        // zigzag int64: read as uint64 and decode
        ulong v = b.ReadUVarInt64();
        long sv = (long)(v >> 1 ^ (ulong)-(long)(v & 1));
        return sv;
    };

    private static FieldDecoder Int8(FieldEncodingInfo _) => (ref b) => (sbyte)b.ReadVarInt32();

    private static bool IsEnumType(string typeName)
    {
        // CS2 enum names follow one of two patterns:
        //   E-prefix:      ECSUsercmd, EPlayerAnimEvent, ERoundEndReason
        //   MixedCase + _t suffix: MoveType_t, DoorState_t, GamePhase_t
        //     (pure-float typedef aliases like GameTime_t are handled explicitly above)
        // "Flags" suffix: CSPlayerBlockingUseAction_t, etc.
        if (typeName.StartsWith('E'))
        {
            return true;
        }

        if (typeName.Contains("Flags", StringComparison.Ordinal))
        {
            return true;
        }

        // Accept _t suffix only for MixedCase names (contains at least one lower-case letter
        // before the _t), which rules out plain typedefs like "float32_t" while keeping
        // DoorState_t, MoveType_t, etc.
        if (typeName.EndsWith("_t", StringComparison.Ordinal) && typeName.Length > 2)
        {
            string stem = typeName[..^2]; // strip "_t"
            if (stem.Any(char.IsLower))
            {
                return true;
            }
        }

        return false;
    }

    private static FieldDecoder QAngle(FieldEncodingInfo enc)
    {
        Vector3Decoder typed = QAngleTyped(enc);
        return (ref b) => typed(ref b);
    }

    private static Vector3Decoder QAngleTyped(FieldEncodingInfo enc)
    {
        // qangle_pitch_yaw: 2 components with BitCount bits each
        if (enc.VarEncoder == "qangle_pitch_yaw")
        {
            int bits = enc.BitCount;
            return (ref b) =>
            {
                float pitch = b.ReadAngle(bits);
                float yaw = b.ReadAngle(bits);
                return new Vector3(pitch, yaw, 0f);
            };
        }

        // qangle_precise: per-component flag + ReadCoordPrecise
        if (enc.VarEncoder == "qangle_precise")
        {
            return (ref b) =>
            {
                bool hasPitch = b.ReadOneBit();
                bool hasYaw = b.ReadOneBit();
                bool hasRoll = b.ReadOneBit();
                float pitch = hasPitch ? b.ReadCoordPrecise() : 0f;
                float yaw = hasYaw ? b.ReadCoordPrecise() : 0f;
                float roll = hasRoll ? b.ReadCoordPrecise() : 0f;
                return new Vector3(pitch, yaw, roll);
            };
        }

        // qangle with fixed bit count
        if (enc.BitCount != 0)
        {
            int bits = enc.BitCount;
            return (ref b) =>
            {
                float pitch = b.ReadAngle(bits);
                float yaw = b.ReadAngle(bits);
                float roll = b.ReadAngle(bits);
                return new Vector3(pitch, yaw, roll);
            };
        }

        // qangle with per-component presence flags
        return (ref b) =>
        {
            bool hasPitch = b.ReadOneBit();
            bool hasYaw = b.ReadOneBit();
            bool hasRoll = b.ReadOneBit();
            float pitch = hasPitch ? b.ReadCoord() : 0f;
            float yaw = hasYaw ? b.ReadCoord() : 0f;
            float roll = hasRoll ? b.ReadCoord() : 0f;
            return new Vector3(pitch, yaw, roll);
        };
    }

    private static FieldDecoder QuantizedFloat(FieldEncodingInfo enc)
    {
        QuantizedFloatEncoding e = ResolveQuantizedEncoding(enc);
        return (ref b) => DecodeQuantized(e, ref b);
    }

    // ── Low-level helpers ─────────────────────────────────────────────────────

    private static ulong ReadFixed64(ref BitBuffer b)
    {
        Span<byte> bytes = stackalloc byte[8];
        b.ReadBitsAsBytes(bytes, 64);
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }

    private static QuantizedFloatEncoding ResolveQuantizedEncoding(FieldEncodingInfo enc)
    {
        if (enc.BitCount == 0 || enc.BitCount >= 32)
        {
            return new QuantizedFloatEncoding(0f, 0f, 0f, 32, QuantizedFlags.Unset);
        }

        float low = enc.LowValue ?? 0f;
        float high = enc.HighValue ?? 1f;

        QuantizedFlags flags = ValidateFlags((QuantizedFlags)enc.EncodeFlags, low, high);

        int bitCount = enc.BitCount;
        int steps = 1 << bitCount;
        float offset = 0f;

        if ((flags & QuantizedFlags.RoundDown) != 0)
        {
            offset = (high - low) / steps;
            high -= offset;
        }
        else if ((flags & QuantizedFlags.RoundUp) != 0)
        {
            offset = (high - low) / steps;
            low += offset;
        }

        if ((flags & QuantizedFlags.EncodeIntegers) != 0)
        {
            float delta = Math.Max(1f, high - low);
            int deltaLog2 = (int)Math.Ceiling(Math.Log2(delta));
            int range = 1 << deltaLog2;
            bitCount = Math.Max(bitCount, deltaLog2);
            steps = 1 << bitCount;
            offset = range / (float)steps;
            high = low + range - offset;
        }

        float decMul = 1f / (steps - 1);

        // Strip flags that would round-trip to themselves (matches demofile-net's optimisation:
        // a RoundDown that quantises Low → Low can be removed since the shortcut is unreachable).
        float Quantize(float value)
        {
            if (value < low)
            {
                return low;
            }

            if (value > high)
            {
                return high;
            }

            float highLowMul = high - low == 0f ? (1u << bitCount) - 1 : ((1u << bitCount) - 1) / (high - low);
            uint i = (uint)((value - low) * highLowMul);
            return low + (high - low) * (i * decMul);
        }

        if ((flags & QuantizedFlags.RoundDown) != 0 && Quantize(low) == low)
        {
            flags &= ~QuantizedFlags.RoundDown;
        }

        if ((flags & QuantizedFlags.RoundUp) != 0 && Quantize(high) == high)
        {
            flags &= ~QuantizedFlags.RoundUp;
        }

        if ((flags & QuantizedFlags.EncodeZero) != 0 && Quantize(0f) == 0f)
        {
            flags &= ~QuantizedFlags.EncodeZero;
        }

        return new QuantizedFloatEncoding(low, high, decMul, bitCount, flags);
    }

    private static FieldDecoder Str(FieldEncodingInfo _) =>
        (ref b) => b.ReadStringUtf8();

    private static string StripTemplateArgs(string typeName)
    {
        int lt = typeName.IndexOf('<');
        return lt >= 0 ? typeName[..lt] : typeName;
    }

    private static FieldDecoder UInt16(FieldEncodingInfo _) => (ref b) => (ushort)b.ReadUVarInt32();
    private static FieldDecoder UInt32(FieldEncodingInfo _) => (ref b) => b.ReadUVarInt32();
    private static FieldDecoder UInt32Raw() => (ref b) => b.ReadUVarInt32();

    private static FieldDecoder UInt64(FieldEncodingInfo enc)
    {
        UInt64Decoder typed = UInt64Typed(enc);
        return (ref b) => typed(ref b);
    }

    /// <summary>
    ///     A typed decoder for the 64-bit unsigned scalar types, the entity handle types and every
    ///     type the factory does not name that is not enum-like (all of them one unsigned varint on
    ///     the wire), or null. A handle is the raw wire varint; masking belongs to the reader.
    /// </summary>
    public static UInt64Decoder? TryCreateUInt64(RuntimeField field)
    {
        FieldEncodingInfo enc = ResolveEncoding(field);
        string type = StripTemplateArgs(field.TypeName);
        UInt64Decoder? varint = type switch
        {
            "uint64" or "ulong" => UInt64Typed(enc),
            "CHandle" or "CStrongHandle" or "CEntityHandle" => static (ref b) => b.ReadUVarInt64(),
            _ => TryCreateKnown(field, enc) is null && !IsEnumLike(field)
                ? static (ref b) => b.ReadUVarInt64()
                : null
        };

        // Same lane, eight raw bits: see Fixed8.
        return varint is not null && IsFixed8(field, enc, type)
            ? static (ref b) => b.ReadByte()
            : varint;
    }

    // The fallback family: every type the factory does not name decodes as one unsigned varint.
    // Enum-like fields carry small values and take the int lane; the rest stay wide.
    private static bool IsEnumLike(RuntimeField field) =>
        (field.Name.Length > 4 && field.Name.StartsWith("m_e", StringComparison.Ordinal) && char.IsUpper(field.Name[3]))
        || IsEnumType(field.TypeName)
        || field.TypeName is "CSPlayerState" or "PlayerConnectedState";

    private static UInt64Decoder UInt64Typed(FieldEncodingInfo enc)
    {
        if (enc.VarEncoder == "fixed64")
        {
            return (ref b) => ReadFixed64(ref b);
        }

        return (ref b) => b.ReadUVarInt64();
    }

    private static FieldDecoder UInt64Raw() => (ref b) => b.ReadUVarInt64();
    private static FieldDecoder UInt8(FieldEncodingInfo _) => (ref b) => (byte)b.ReadUVarInt32();

    private static QuantizedFlags ValidateFlags(QuantizedFlags flags, float low, float high)
    {
        if (flags == QuantizedFlags.Unset)
        {
            return flags;
        }

        if (low == 0f && (flags & QuantizedFlags.RoundDown) != 0
            || high == 0f && (flags & QuantizedFlags.RoundUp) != 0)
        {
            flags &= ~QuantizedFlags.EncodeZero;
        }

        if (low == 0f && (flags & QuantizedFlags.EncodeZero) != 0)
        {
            flags |= QuantizedFlags.RoundDown;
            flags &= ~QuantizedFlags.EncodeZero;
        }

        if (high == 0f && (flags & QuantizedFlags.EncodeZero) != 0)
        {
            flags |= QuantizedFlags.RoundUp;
            flags &= ~QuantizedFlags.EncodeZero;
        }

        if (low > 0f || high < 0f)
        {
            flags &= ~QuantizedFlags.EncodeZero;
        }

        if ((flags & QuantizedFlags.EncodeIntegers) != 0)
        {
            flags = QuantizedFlags.EncodeIntegers;
        }

        return flags;
    }

    private static FieldDecoder Vec2(FieldEncodingInfo enc)
    {
        FieldDecoder fd = Float(enc);
        return (ref b) =>
        {
            float x = (float)fd(ref b)!;
            float y = (float)fd(ref b)!;
            return new Vector2(x, y);
        };
    }

    // ── Vectors ───────────────────────────────────────────────────────────────

    private static FieldDecoder Vec3(FieldEncodingInfo enc)
    {
        Vector3Decoder typed = Vec3Typed(enc);
        return (ref b) => typed(ref b);
    }

    /// <summary>
    ///     A typed decoder for the three-component vector and angle types, or null for any other
    ///     type. What the vector lane stores; the boxing decoders above wrap the same code.
    /// </summary>
    public static Vector3Decoder? TryCreateVector3(RuntimeField field)
    {
        FieldEncodingInfo enc = ResolveEncoding(field);
        return StripTemplateArgs(field.TypeName) switch
        {
            "Vector" or "VectorWS" => Vec3Typed(enc),
            "QAngle" => QAngleTyped(enc),
            _ => null
        };
    }

    private static Vector3Decoder Vec3Typed(FieldEncodingInfo enc)
    {
        if (enc.VarEncoder == "normal")
        {
            return (ref b) => b.Read3BitNormal();
        }

        FloatDecoder fd = BuildFloatDecoder(enc);
        return (ref b) =>
        {
            float x = fd(ref b);
            float y = fd(ref b);
            float z = fd(ref b);
            return new Vector3(x, y, z);
        };
    }

    private static FieldDecoder Vec4(FieldEncodingInfo enc)
    {
        FieldDecoder fd = Float(enc);
        return (ref b) =>
        {
            float x = (float)fd(ref b)!;
            float y = (float)fd(ref b)!;
            float z = (float)fd(ref b)!;
            float w = (float)fd(ref b)!;
            return new Vector4(x, y, z, w);
        };
    }

    [Flags]
    private enum QuantizedFlags
    {
        Unset = 0,
        RoundDown = 1,
        RoundUp = 2,
        EncodeZero = 4,
        EncodeIntegers = 8
    }

    private readonly record struct QuantizedFloatEncoding(float Low, float High, float DecMul, int BitCount, QuantizedFlags Flags);
}
