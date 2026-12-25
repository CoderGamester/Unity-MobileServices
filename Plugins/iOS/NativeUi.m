#import <UIKit/UIKit.h>
#import <StoreKit/StoreKit.h>
#import <SafariServices/SafariServices.h>

extern UIViewController *UnityGetGLViewController();

NSString *ToNSString(char* string) {
    return [NSString stringWithUTF8String:string];
}

typedef void (*AlertButtonCallback)(int64_t requestId, int buttonIndex);

static const int GameLoversDismissedButtonIndex = -1;

@interface GameLoversAlertPresentation : NSObject <UIPopoverPresentationControllerDelegate>
@property(nonatomic) int64_t requestId;
@property(nonatomic, strong) UIAlertController *controller;
@property(nonatomic) AlertButtonCallback callback;
@end

static int64_t GameLoversLatestAlertId;
static GameLoversAlertPresentation *GameLoversRequestedAlert;
static GameLoversAlertPresentation *GameLoversPresentedAlert;
static BOOL GameLoversAlertTransitioning;

static void GameLoversAdvanceAlertPresentation(void);

static void GameLoversHandleAlertResult(int64_t requestId, int buttonIndex)
{
    GameLoversAlertPresentation *request = GameLoversRequestedAlert;
    if (request == nil || request.requestId != requestId)
    {
        return;
    }

    GameLoversRequestedAlert = nil;
    dispatch_async(dispatch_get_main_queue(), ^{
        GameLoversAdvanceAlertPresentation();
    });
    request.callback(requestId, buttonIndex);
}

@implementation GameLoversAlertPresentation

- (void)presentationControllerDidDismiss:(UIPresentationController *)presentationController
{
    GameLoversHandleAlertResult(self.requestId, GameLoversDismissedButtonIndex);
}

- (void)popoverPresentationControllerDidDismissPopover:(UIPopoverPresentationController *)popoverPresentationController
{
    GameLoversHandleAlertResult(self.requestId, GameLoversDismissedButtonIndex);
}

@end

static void GameLoversAdvanceAlertPresentation(void)
{
    if (GameLoversAlertTransitioning)
    {
        return;
    }

    GameLoversAlertPresentation *presented = GameLoversPresentedAlert;
    if (presented != nil && presented.controller.presentingViewController == nil)
    {
        GameLoversPresentedAlert = nil;
        presented = nil;
    }

    GameLoversAlertPresentation *requested = GameLoversRequestedAlert;
    if (presented == requested)
    {
        return;
    }

    if (presented != nil)
    {
        GameLoversAlertTransitioning = YES;
        void (^afterDismiss)(void) = ^{
            GameLoversPresentedAlert = nil;
            GameLoversAlertTransitioning = NO;
            GameLoversAdvanceAlertPresentation();
        };

        // UIKit can already be dismissing a tapped action. Wait for it before presenting the replacement.
        UIAlertController *controller = presented.controller;
        if (controller.isBeingDismissed &&
            [controller.transitionCoordinator animateAlongsideTransition:nil completion:^(id<UIViewControllerTransitionCoordinatorContext> context) {
                afterDismiss();
            }])
        {
            return;
        }

        [controller dismissViewControllerAnimated:requested == nil completion:afterDismiss];
        return;
    }

    UIViewController *root = UnityGetGLViewController();
    if (root == nil || root.presentedViewController != nil)
    {
        GameLoversHandleAlertResult(requested.requestId, GameLoversDismissedButtonIndex);
        return;
    }

    UIAlertController *controller = requested.controller;
    // UIKit owns the presentation delegate for ordinary alerts.
    if (controller.preferredStyle == UIAlertControllerStyleActionSheet)
    {
        UIPopoverPresentationController *popover = controller.popoverPresentationController;
        if (popover != nil)
        {
            popover.delegate = requested;
            popover.sourceView = root.view;
            popover.sourceRect = CGRectMake(CGRectGetMidX(root.view.bounds), CGRectGetMidY(root.view.bounds), 0, 0);
            popover.permittedArrowDirections = 0;
        }
        else
        {
            controller.presentationController.delegate = requested;
        }
    }

    GameLoversPresentedAlert = requested;
    GameLoversAlertTransitioning = YES;
    [root presentViewController:controller animated:YES completion:^{
        GameLoversAlertTransitioning = NO;
        GameLoversAdvanceAlertPresentation();
    }];
}

void _GameLoversAlertMessage(int64_t requestId, bool isSheet, char *title, char *message, char **buttonsText,
                            int *buttonsStyle, int buttonsLength, AlertButtonCallback buttonCallback)
{
    // Copy the marshaled strings and styles before the managed call returns.
    NSString *alertTitle = ToNSString(title);
    NSString *alertMessage = ToNSString(message);
    NSMutableArray<NSString *> *labels = [NSMutableArray arrayWithCapacity:buttonsLength];
    NSMutableArray<NSNumber *> *styles = [NSMutableArray arrayWithCapacity:buttonsLength];
    for (int i = 0; i < buttonsLength; i++)
    {
        [labels addObject:ToNSString(buttonsText[i])];
        [styles addObject:@(buttonsStyle[i])];
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        if (requestId <= GameLoversLatestAlertId)
        {
            return;
        }

        GameLoversLatestAlertId = requestId;
        UIAlertControllerStyle style = isSheet ? UIAlertControllerStyleActionSheet : UIAlertControllerStyleAlert;
        UIAlertController *controller = [UIAlertController alertControllerWithTitle:alertTitle message:alertMessage preferredStyle:style];
        for (int i = 0; i < buttonsLength; i++)
        {
            UIAlertAction *action = [UIAlertAction actionWithTitle:labels[i] style:(UIAlertActionStyle)styles[i].intValue handler:^(UIAlertAction *selected) {
                GameLoversHandleAlertResult(requestId, i);
            }];
            [controller addAction:action];
        }

        GameLoversAlertPresentation *request = [GameLoversAlertPresentation new];
        request.requestId = requestId;
        request.controller = controller;
        request.callback = buttonCallback;
        GameLoversRequestedAlert = request;
        GameLoversAdvanceAlertPresentation();
    });
}

void _GameLoversDismissAlert(int64_t requestId)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        if (requestId < GameLoversLatestAlertId)
        {
            return;
        }

        GameLoversLatestAlertId = requestId;
        GameLoversRequestedAlert = nil;
        GameLoversAdvanceAlertPresentation();
    });
}

void _GameLoversToastMessage (char* message, BOOL isLongDuration)
{
    float duration = isLongDuration ? 3.5 : 2;
    UIAlertController *alert = [UIAlertController alertControllerWithTitle:nil message:ToNSString(message) preferredStyle:UIAlertControllerStyleAlert];

    [UnityGetGLViewController() presentViewController:alert animated:YES completion:nil];

    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, duration * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        [alert dismissViewControllerAnimated:YES completion:nil];
    });
}

void _GameLoversRequestReview(void)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        if (@available(iOS 14.0, *))
        {
            UIViewController *vc = UnityGetGLViewController();
            UIWindowScene *scene = (UIWindowScene *)vc.view.window.windowScene;
            if (scene != nil)
            {
                [SKStoreReviewController requestReviewInScene:scene];
                return;
            }
        }
        // iOS 10.3 - 13.x fallback (and the unlikely case where windowScene is nil on iOS 14+).
        if ([SKStoreReviewController respondsToSelector:@selector(requestReview)])
        {
            [SKStoreReviewController requestReview];
        }
    });
}

void _GameLoversShare(const char *text, const char *url, const char *imagePath)
{
    NSString *nsText      = (text != NULL && *text != 0)           ? [NSString stringWithUTF8String:text]      : nil;
    NSString *nsUrl       = (url != NULL && *url != 0)             ? [NSString stringWithUTF8String:url]       : nil;
    NSString *nsImagePath = (imagePath != NULL && *imagePath != 0) ? [NSString stringWithUTF8String:imagePath] : nil;

    dispatch_async(dispatch_get_main_queue(), ^{
        NSMutableArray *items = [NSMutableArray array];

        if (nsText != nil)
        {
            [items addObject:nsText];
        }

        if (nsUrl != nil)
        {
            NSURL *parsedUrl = [NSURL URLWithString:nsUrl];
            if (parsedUrl != nil)
            {
                [items addObject:parsedUrl];
            }
            else
            {
                [items addObject:nsUrl];
            }
        }

        if (nsImagePath != nil)
        {
            UIImage *image = [UIImage imageWithContentsOfFile:nsImagePath];
            if (image != nil)
            {
                [items addObject:image];
            }
            else
            {
                NSLog(@"[GameLovers.MobileServices] Share: failed to load image at path %@", nsImagePath);
            }
        }

        if ([items count] == 0)
        {
            NSLog(@"[GameLovers.MobileServices] Share called with no content; skipping.");
            return;
        }

        UIActivityViewController *activityVc = [[UIActivityViewController alloc] initWithActivityItems:items applicationActivities:nil];
        UIViewController *root = UnityGetGLViewController();

        // iPad popover anchor: centre of the root view, zero-sized rect (avoids assertion).
        if (activityVc.popoverPresentationController != nil)
        {
            activityVc.popoverPresentationController.sourceView = root.view;
            activityVc.popoverPresentationController.sourceRect = CGRectMake(CGRectGetMidX(root.view.bounds),
                                                                              CGRectGetMidY(root.view.bounds),
                                                                              0,
                                                                              0);
            activityVc.popoverPresentationController.permittedArrowDirections = 0;
        }

        [root presentViewController:activityVc animated:YES completion:nil];
    });
}

// In-app browser. SFSafariViewController only accepts http and https URLs, which the managed caller guarantees.
void _GameLoversOpenInAppBrowser(const char *url)
{
    NSURL *target = [NSURL URLWithString:[NSString stringWithUTF8String:url]];
    if (target == nil)
    {
        return;
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        SFSafariViewController *browser = [[SFSafariViewController alloc] initWithURL:target];
        [UnityGetGLViewController() presentViewController:browser animated:YES completion:nil];
    });
}
