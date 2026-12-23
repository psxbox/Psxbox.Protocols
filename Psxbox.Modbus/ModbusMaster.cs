using Psxbox.Streams;
using Psxbox.Utils;

namespace Psxbox.Modbus;

public class ModbusMaster(IStream stream, IModbusWrapper modbusWrapper)
{

    public async Task<bool[]> ReadCoils(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildReadCoilsRequest(slaveId, startAddress, count);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.ReadCoilsFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);
        byte[] bytes = ModbusHelpers.ParseReadCoilsResponse(response);
        var result = Converters.ByteArrayToBoolArray(span: bytes, reverse: false);

        return result[..count];
    }

    public async Task<bool[]> ReadDiscreteInputs(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildReadDiscreteInputsRequest(slaveId, startAddress, count);

        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();

        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.ReadDiscreteInputsFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        var bytes = ModbusHelpers.ParseReadDiscreteInputsResponse(response);
        var result = Converters.ByteArrayToBoolArray(span: bytes, reverse: false);

        return result[..count];
    }

    public async Task<byte[]> ReadHoldingRegistersAsBytes(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildReadHoldingRegistersRequest(slaveId, startAddress, count);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.ReadHoldingRegistersFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        return ModbusHelpers.ParseReadHoldingRegistersResponse(response);
    }

    public async Task<ushort[]> ReadHoldingRegistersAsUshorts(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
    {
        var result = await ReadHoldingRegistersAsBytes(slaveId, startAddress, count, cancellationToken).ConfigureAwait(false);
        return ModbusHelpers.BytesToUshorts(result);
    }

    public async Task<byte[]> ReadInputRegistersAsBytes(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildReadInputRegistersRequest(slaveId, startAddress, count);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.ReadInputRegistersFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        return ModbusHelpers.ParseReadInputRegistersResponse(response);
    }

    public async Task<ushort[]> ReadInputRegistersAsUshorts(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
    {
        var result = await ReadInputRegistersAsBytes(slaveId, startAddress, count, cancellationToken).ConfigureAwait(false);
        return ModbusHelpers.BytesToUshorts(result);
    }

    public async Task WriteSingleCoil(byte slaveId, ushort address, bool value, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildWriteSingleCoilRequest(slaveId, address, value);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.WriteSingleCoilFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        // Check equality values
        ModbusHelpers.ParseWriteSingleCoilResponse(response, address, value);
    }

    public async Task WriteSingleRegister(byte slaveId, ushort address, ushort value, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildWriteSingleRegisterRequest(slaveId, address, value);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.WriteSingleRegisterFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        // Check equality values
        ModbusHelpers.ParseWriteSingleRegisterResponse(response, address, value);
    }

    public async Task WriteMultipleCoils(byte slaveId, ushort startAddress, ushort count, bool[] values, CancellationToken cancellationToken = default)
    {
        if (values.Length != count)
            throw new ArgumentException($"Values length {values.Length} is not equal to count {count}", nameof(values));

        var bytes = Converters.BoolArrayToByteArray(values);

        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildWriteMultipleCoilsRequest(slaveId, startAddress, count, bytes);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.WriteMultipleCoilsFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        // Check equality values
        ModbusHelpers.ParseWriteMultipleCoilsResponse(response, startAddress, count);
    }

    public async Task WriteMultipleRegisters(byte slaveId, ushort startAddress, ushort count, ushort[] values, CancellationToken cancellationToken = default)
    {
        (byte[] request, int responseSize, ushort transactionId) = modbusWrapper.BuildWriteMultipleRegistersRequest(slaveId, startAddress, count, values);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadResponse(stream, slaveId, ModbusHelpers.WriteMultipleRegistersFunc, responseSize, transactionId, cancellationToken)
            .ConfigureAwait(false);

        // Check equality values
        ModbusHelpers.ParseWriteMultipleRegistersResponse(response, startAddress, count);
    }

    /// <summary>
    /// Nostandart (ishlab chiqaruvchiga xos) funksiyani bajaradi.
    /// </summary>
    /// <param name="slaveId">Qurilma manzili</param>
    /// <param name="functionCode">Funksiya kodi, 1..127</param>
    /// <param name="data">Funksiya kodidan keyingi baytlar</param>
    /// <param name="responseLength">RTU'da javob uzunligini aniqlash qoidasi (TCP va ASCII'da ishlatilmaydi)</param>
    /// <param name="cancellationToken">Bekor qilish tokeni</param>
    /// <returns>Javobning funksiya kodidan keyingi baytlari, nazorat yig'indisisiz</returns>
    /// <exception cref="ModbusException">Qurilma xato kodi qaytardi</exception>
    public async Task<byte[]> ExecuteCustomFunction(byte slaveId, byte functionCode, byte[] data,
        ModbusResponseLength responseLength, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(responseLength);

        (byte[] request, ushort transactionId) = modbusWrapper.BuildCustomRequest(slaveId, functionCode, data);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush();
        await stream.WriteAsync(request).ConfigureAwait(false);

        byte[] response = await modbusWrapper
            .ReadCustomResponse(stream, slaveId, functionCode, responseLength, transactionId, cancellationToken)
            .ConfigureAwait(false);

        return response[2..];
    }
}
