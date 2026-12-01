using Foundation;
using ObjCRuntime;
using UIKit;

namespace MAUIDesigner.Fresh.App;

/// <summary>
/// Observes every event before UIKit dispatches it, so designer gestures can read the
/// keyboard state (modifiers, Space) that UIKit otherwise only reports per event.
/// </summary>
[Register("DesignerApplication")]
public sealed class DesignerApplication : UIApplication
{
	public DesignerApplication(NativeHandle handle)
		: base(handle)
	{
	}

	public override void SendEvent(UIEvent uievent)
	{
		MacDesignerInput.Observe(uievent);
		base.SendEvent(uievent);
	}
}
