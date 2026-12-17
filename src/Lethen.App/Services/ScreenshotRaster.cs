using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.App.Services;

internal static class ScreenshotRaster
{
    public static BitmapSource Apply(BitmapSource source,ScreenshotEdit edit,double scale,CancellationToken token)
    {
        int w=source.PixelWidth,h=source.PixelHeight,stride=checked(w*4);byte[] pixels=new byte[checked(stride*h)];byte[]? working=null;
        try
        {
            var converted=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);converted.CopyPixels(pixels,stride,0);
            var raw=edit.Area;int left=Math.Clamp((int)Math.Floor(raw.Left*scale),0,w),top=Math.Clamp((int)Math.Floor(raw.Top*scale),0,h),right=Math.Clamp((int)Math.Ceiling(raw.Right*scale),0,w),bottom=Math.Clamp((int)Math.Ceiling(raw.Bottom*scale),0,h);
            if(edit.Tool==ScreenshotTool.Black)
            {
                for(int y=top;y<bottom;y++){token.ThrowIfCancellationRequested();for(int x=left;x<right;x++){int p=y*stride+x*4;pixels[p]=pixels[p+1]=pixels[p+2]=0;pixels[p+3]=255;}}
            }
            else if(edit.Tool==ScreenshotTool.Pixelate)
            {
                int block=Math.Max(2,(int)Math.Round(edit.PixelSize*scale));
                for(int by=top;by<bottom;by+=block){token.ThrowIfCancellationRequested();for(int bx=left;bx<right;bx+=block)
                {
                    int endX=Math.Min(right,bx+block),endY=Math.Min(bottom,by+block),n=(endX-bx)*(endY-by);long b=0,g=0,r=0;
                    for(int y=by;y<endY;y++)for(int x=bx;x<endX;x++){int p=y*stride+x*4;b+=pixels[p];g+=pixels[p+1];r+=pixels[p+2];}
                    for(int y=by;y<endY;y++)for(int x=bx;x<endX;x++){int p=y*stride+x*4;pixels[p]=(byte)(b/n);pixels[p+1]=(byte)(g/n);pixels[p+2]=(byte)(r/n);pixels[p+3]=255;}
                }}
            }
            else if(edit.Tool==ScreenshotTool.Blur)
            {
                int radius=(int)Math.Round(edit.Blur*scale);
                if(radius>0)
                {
                    working=(byte[])pixels.Clone();Blur(working,w,h,radius,token);
                    double edge=EdgeWidth(raw,edit.BlurEdge)*scale;
                    double x0=raw.Left*scale,x1=raw.Right*scale,y0=raw.Top*scale,y1=raw.Bottom*scale;
                    for(int y=top;y<bottom;y++)
                    {
                        token.ThrowIfCancellationRequested();
                        double vertical=edge>0?SmoothEdge(Math.Min(y+.5-y0,y1-y-.5)/edge):1;
                        for(int x=left;x<right;x++)
                        {
                            double weight=edge>0?vertical*SmoothEdge(Math.Min(x+.5-x0,x1-x-.5)/edge):1;
                            int p=y*stride+x*4;
                            for(int channel=0;channel<3;channel++)
                                pixels[p+channel]=(byte)Math.Round(pixels[p+channel]+(working[p+channel]-pixels[p+channel])*weight);
                        }
                    }
                }
            }
            else
            {
                int radius=(int)Math.Round(edit.Blur*scale);
                if(radius>0){working=(byte[])pixels.Clone();Blur(working,w,h,radius,token);}
                var input=working??pixels;
                double edge=EdgeWidth(raw,edit.BlurEdge)*scale,edgeSquared=edge*edge;
                double x0=raw.Left*scale,x1=raw.Right*scale,y0=raw.Top*scale,y1=raw.Bottom*scale;
                for(int y=0;y<h;y++)
                {
                    double dy=Math.Max(0,Math.Max(y0-y-.5,y+.5-y1));
                    token.ThrowIfCancellationRequested();for(int x=0;x<w;x++)
                    {
                        if(x>=left&&x<right&&y>=top&&y<bottom)continue;
                        double dx=Math.Max(0,Math.Max(x0-x-.5,x+.5-x1));
                        double distanceSquared=dx*dx+dy*dy;
                        double weight=distanceSquared<edgeSquared?SmoothEdge(Math.Sqrt(distanceSquared)/edge):1;
                        int p=y*stride+x*4;
                        double b=input[p],g=input[p+1],r=input[p+2];
                        if(edit.Saturation<1)
                        {
                            double gray=.0722*b+.7152*g+.2126*r;
                            b=gray+(b-gray)*edit.Saturation;
                            g=gray+(g-gray)*edit.Saturation;
                            r=gray+(r-gray)*edit.Saturation;
                        }
                        if(edit.Brightness!=0)
                        {
                            b=AdjustBrightness(b,edit.Brightness);
                            g=AdjustBrightness(g,edit.Brightness);
                            r=AdjustBrightness(r,edit.Brightness);
                        }
                        pixels[p]=Blend(pixels[p],b,weight);
                        pixels[p+1]=Blend(pixels[p+1],g,weight);
                        pixels[p+2]=Blend(pixels[p+2],r,weight);
                        pixels[p+3]=Blend(pixels[p+3],255,weight);
                    }
                }
            }
            token.ThrowIfCancellationRequested();var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,stride);result.Freeze();return result;
        }
        finally{Array.Clear(pixels);if(working is not null)Array.Clear(working);}
    }
    private static double EdgeWidth(Rect bounds,double setting)
    {
        if(setting<=0)return 0;
        double shortSide=Math.Min(bounds.Width,bounds.Height);
        double softness=Math.Clamp((setting-2)/8,0,1);
        // Scale the transition with the selection so it stays visible on large captures.
        return Math.Min(shortSide/2,Math.Max(3+13*softness,shortSide*(.03+.32*softness)));
    }
    private static byte Blend(byte source,double effect,double weight)=>
        (byte)Math.Clamp(source+(effect-source)*weight,0,255);
    private static double SmoothEdge(double distance)
    {
        double t=Math.Clamp(distance,0,1);
        return t*t*(3-2*t);
    }
    private static double AdjustBrightness(double channel,double brightness)=>brightness<0?channel*(1+brightness):channel+(255-channel)*brightness;
    private static void Blur(byte[] pixels,int width,int height,int radius,CancellationToken token)
    {
        var scratch=new byte[pixels.Length];int stride=width*4;
        try
        {
            // Two linear-time box passes per axis approximate a soft blur with bounded memory.
            for(int pass=0;pass<2;pass++)
            {
                for(int y=0;y<height;y++)
                {
                    token.ThrowIfCancellationRequested();int row=y*stride;
                    for(int channel=0;channel<3;channel++)
                    {
                        long sum=0;for(int i=-radius;i<=radius;i++)sum+=pixels[row+Math.Clamp(i,0,width-1)*4+channel];
                        for(int x=0;x<width;x++){scratch[row+x*4+channel]=(byte)(sum/(radius*2+1));sum-=pixels[row+Math.Clamp(x-radius,0,width-1)*4+channel];sum+=pixels[row+Math.Clamp(x+radius+1,0,width-1)*4+channel];}
                    }
                }
                for(int x=0;x<width;x++)
                {
                    if((x&63)==0)token.ThrowIfCancellationRequested();
                    for(int channel=0;channel<3;channel++)
                    {
                        long sum=0;for(int i=-radius;i<=radius;i++)sum+=scratch[Math.Clamp(i,0,height-1)*stride+x*4+channel];
                        for(int y=0;y<height;y++){pixels[y*stride+x*4+channel]=(byte)(sum/(radius*2+1));sum-=scratch[Math.Clamp(y-radius,0,height-1)*stride+x*4+channel];sum+=scratch[Math.Clamp(y+radius+1,0,height-1)*stride+x*4+channel];}
                    }
                }
            }
        }
        finally{Array.Clear(scratch);}
    }
}
