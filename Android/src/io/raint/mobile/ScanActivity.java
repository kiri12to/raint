package io.raint.mobile;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.hardware.Camera;
import android.os.Bundle;
import android.os.SystemClock;
import android.view.Gravity;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;
import com.google.zxing.ReaderException;
import java.util.Arrays;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;

@SuppressWarnings("deprecation")
public final class ScanActivity extends Activity implements SurfaceHolder.Callback {
    private final ExecutorService decoder = Executors.newSingleThreadExecutor();
    private final AtomicBoolean scanning = new AtomicBoolean();
    private Camera camera;
    private boolean resumed, surfaceReady;
    private SurfaceHolder surface;
    private TextView hint;
    private long previous;
    private int generation;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().setStatusBarColor(0xff101013);
        getWindow().setNavigationBarColor(0xff101013);
        FrameLayout page = new FrameLayout(this);
        page.setBackgroundColor(0xff101013);
        SurfaceView preview = new SurfaceView(this);
        page.addView(preview, new FrameLayout.LayoutParams(-1,-1));
        preview.getHolder().addCallback(this);
        page.addView(new Guide(), new FrameLayout.LayoutParams(-1,-1));
        LinearLayout footer = new LinearLayout(this);
        footer.setOrientation(LinearLayout.VERTICAL);
        footer.setPadding(dp(20),dp(16),dp(20),dp(22));
        footer.setBackgroundColor(0xee101013);
        FrameLayout.LayoutParams bottom = new FrameLayout.LayoutParams(-1,-2,Gravity.BOTTOM);
        bottom.bottomMargin = dp(20);
        page.addView(footer,bottom);
        hint = new TextView(this);
        hint.setText("Point at the QR code in Raint on your PC.");
        hint.setTextColor(0xfff1edf0);
        hint.setTextSize(17);
        footer.addView(hint);
        Button cancel = new Button(this);
        cancel.setText("Cancel");
        cancel.setOnClickListener(v -> finish());
        footer.addView(cancel);
        setContentView(page);
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{Manifest.permission.CAMERA},1);
    }

    @Override protected void onResume() { super.onResume(); resumed=true; open(); }
    @Override protected void onPause() { resumed=false; closeCamera(); super.onPause(); }
    @Override protected void onDestroy() { decoder.shutdownNow(); super.onDestroy(); }
    @Override public void surfaceCreated(SurfaceHolder holder) { surface=holder;surfaceReady=true;open(); }
    @Override public void surfaceChanged(SurfaceHolder holder,int format,int width,int height) { }
    @Override public void surfaceDestroyed(SurfaceHolder holder) { surfaceReady=false;closeCamera(); }

    @Override public void onRequestPermissionsResult(int request,String[] names,int[] results) {
        super.onRequestPermissionsResult(request,names,results);
        if (request != 1) return;
        if (results.length == 0 || results[0] != PackageManager.PERMISSION_GRANTED)
            fail("Camera access is off. Allow it to scan, or paste the pairing code.");
        else open();
    }

    private int dp(int value) { return Math.round(value*getResources().getDisplayMetrics().density); }

    private void open() {
        if (!resumed || !surfaceReady || camera != null || isFinishing() ||
            checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) return;
        try {
            Camera.CameraInfo info = new Camera.CameraInfo();
            int index = -1;
            for (int i=0;i<Camera.getNumberOfCameras();i++) {
                Camera.getCameraInfo(i,info);
                if (info.facing == Camera.CameraInfo.CAMERA_FACING_BACK) { index=i;break; }
            }
            if (index<0) { fail("A rear camera is unavailable. Paste the pairing code instead.");return; }
            camera = Camera.open(index);
            Camera.Parameters options = camera.getParameters();
            Camera.Size best = options.getPreviewSize();
            int distance = Integer.MAX_VALUE;
            for (Camera.Size option:options.getSupportedPreviewSizes()) {
                int next = Math.abs(option.width*option.height-1280*720);
                if (next<distance) { best=option;distance=next; }
            }
            options.setPreviewSize(best.width,best.height);
            List<String> modes=options.getSupportedFocusModes();
            if (modes!=null && modes.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE))
                options.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            camera.setParameters(options);
            int angle=getWindowManager().getDefaultDisplay().getRotation()*90;
            camera.setDisplayOrientation((info.orientation-angle+360)%360);
            camera.setPreviewDisplay(surface);
            Camera.Size actual=camera.getParameters().getPreviewSize();
            int w=actual.width,h=actual.height,session=++generation;
            camera.setPreviewCallback((frame,device)->tryFrame(frame,w,h,session));
            camera.startPreview();
        } catch (Exception e) {
            closeCamera();
            fail("The camera could not start. Paste the pairing code instead.");
        }
    }

    private void closeCamera() {
        generation++;
        if (camera == null) return;
        try { camera.setPreviewCallback(null);camera.stopPreview(); }
        catch (RuntimeException ignored) { }
        finally { camera.release();camera=null; }
    }

    private void tryFrame(byte[] frame,int width,int height,int session) {
        long clock=SystemClock.elapsedRealtime();
        if (frame==null || frame.length<width*height || clock-previous<170 || !scanning.compareAndSet(false,true)) return;
        previous=clock;
        byte[] luma=Arrays.copyOf(frame,width*height);
        decoder.execute(()->{
            try {
                String value=PairingQrDecoder.decode(luma,width,height);
                runOnUiThread(()->{
                    if (!resumed || session!=generation || isFinishing()) return;
                    setResult(RESULT_OK,new Intent().putExtra("code",value));finish();
                });
            } catch (IllegalArgumentException notRaint) {
                runOnUiThread(()->{
                    if (resumed&&!isFinishing())hint.setText("Use the QR shown in Raint's Phone sync menu.");
                });
            } catch (ReaderException noCode) { }
            finally { scanning.set(false); }
        });
    }

    private void fail(String message) {
        setResult(RESULT_CANCELED,new Intent().putExtra("error",message));
        finish();
    }

    private final class Guide extends View {
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        Guide() { super(ScanActivity.this); }
        @Override protected void onDraw(Canvas canvas) {
            float side=Math.min(getWidth()*.72f,getHeight()*.52f);
            float x=(getWidth()-side)/2,y=(getHeight()-side)/2-dp(22);
            paint.setColor(0xfff1edf0);paint.setStrokeWidth(dp(2));paint.setStyle(Paint.Style.STROKE);
            canvas.drawRoundRect(x,y,x+side,y+side,dp(12),dp(12),paint);
        }
    }
}
