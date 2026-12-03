package io.raint.mobile;

import com.google.zxing.BinaryBitmap;
import com.google.zxing.PlanarYUVLuminanceSource;
import com.google.zxing.ReaderException;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;

final class PairingQrDecoder {
    static String decode(byte[] frame,int width,int height) throws ReaderException {
        PlanarYUVLuminanceSource luminance=new PlanarYUVLuminanceSource(frame,width,height,0,0,width,height,false);
        String value=new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(luminance))).getText();
        new Peer(value);
        return value;
    }
}
