#import <UIKit/UIKit.h>

extern "C" {
    void TriggerImpactFeedback(int style) {
        UIImpactFeedbackStyle feedbackStyle;
        switch (style) {
            case 0:  feedbackStyle = UIImpactFeedbackStyleLight;  break;
            case 1:  feedbackStyle = UIImpactFeedbackStyleMedium; break;
            default: feedbackStyle = UIImpactFeedbackStyleHeavy;  break;
        }
        UIImpactFeedbackGenerator *generator =
            [[UIImpactFeedbackGenerator alloc] initWithStyle:feedbackStyle];
        [generator prepare];
        [generator impactOccurred];
    }
}
