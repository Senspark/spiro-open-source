// AppleSignInPlugin.mm — Sign In with Apple bridge for AppleLoginService.
//
// AuthenticationServices is a builtin iOS framework (no CocoaPods/SPM resolution
// needed, unlike GoogleSignIn) — follows FitnessPlugin.mm's singleton-class +
// flat-C-bridge structure. Apple has no API to silently re-authenticate or to
// "sign out" a Sign In with Apple session — only the interactive sign-in request
// is exposed here.

#import <AuthenticationServices/AuthenticationServices.h>
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>

extern UIViewController *UnityGetGLViewController();
extern void UnityPause(int pause);

@interface SpiroAppleSignIn : NSObject <ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding>
+ (instancetype)shared;
- (void)signInWithCallback:(void (*)(const char *))callback;
@end

@implementation SpiroAppleSignIn {
    void (*_signInCallback)(const char *);
    ASAuthorizationController *_controller; // retained so ARC doesn't release it before the delegate fires
}

+ (instancetype)shared {
    static SpiroAppleSignIn *instance = nil;
    static dispatch_once_t token;
    dispatch_once(&token, ^{ instance = [[SpiroAppleSignIn alloc] init]; });
    return instance;
}

- (void)signInWithCallback:(void (*)(const char *))callback {
    _signInCallback = callback;

    ASAuthorizationAppleIDProvider *provider = [[ASAuthorizationAppleIDProvider alloc] init];
    ASAuthorizationAppleIDRequest *request = [provider createRequest];
    request.requestedScopes = @[ ASAuthorizationScopeFullName, ASAuthorizationScopeEmail ];

    _controller = [[ASAuthorizationController alloc] initWithAuthorizationRequests:@[ request ]];
    _controller.delegate = self;
    _controller.presentationContextProvider = self;

    UnityPause(true);
    [_controller performRequests];
}

- (ASPresentationAnchor)presentationAnchorForAuthorizationController:(ASAuthorizationController *)controller {
    return UnityGetGLViewController().view.window;
}

- (NSString *)stringFromData:(NSData *)data {
    if (data == nil) return nil;
    return [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
}

- (NSString *)errorCodeFor:(NSError *)error {
    if (error.domain != ASAuthorizationErrorDomain) return @"UNKNOWN";
    switch ((ASAuthorizationError)error.code) {
        case ASAuthorizationErrorCanceled:        return @"CANCELED";
        case ASAuthorizationErrorFailed:          return @"FAILED";
        case ASAuthorizationErrorInvalidResponse: return @"INVALID_RESPONSE";
        case ASAuthorizationErrorNotHandled:      return @"NOT_HANDLED";
        default:                                  return @"UNKNOWN";
    }
}

- (void)authorizationController:(ASAuthorizationController *)controller
    didCompleteWithAuthorization:(ASAuthorization *)authorization {
    _controller = nil;
    UnityPause(false);

    ASAuthorizationAppleIDCredential *credential = (ASAuthorizationAppleIDCredential *)authorization.credential;
    NSMutableDictionary *result = [NSMutableDictionary dictionary];
    result[@"success"] = @YES;
    result[@"userId"] = credential.user ?: @"";
    result[@"identityToken"] = [self stringFromData:credential.identityToken] ?: @"";
    NSString *authCode = [self stringFromData:credential.authorizationCode];
    if (authCode != nil) result[@"authorizationCode"] = authCode;

    // email/fullName are only ever non-nil on the FIRST authorization for a given
    // Apple ID + app pair — omit the keys entirely (rather than emitting empty
    // strings) when absent, so the C# side gets an unambiguous "missing" signal.
    if (credential.email != nil) result[@"email"] = credential.email;
    if (credential.fullName != nil) {
        NSString *fullName = [NSPersonNameComponentsFormatter localizedStringFromPersonNameComponents:credential.fullName
                                                                                                  style:NSPersonNameComponentsFormatterStyleDefault
                                                                                                options:0];
        if (fullName.length > 0) result[@"fullName"] = fullName;
    }

    NSData *jsonData = [NSJSONSerialization dataWithJSONObject:result options:0 error:nil];
    NSString *json = [[NSString alloc] initWithData:jsonData encoding:NSUTF8StringEncoding];

    void (*callback)(const char *) = _signInCallback;
    _signInCallback = NULL;
    if (callback != NULL) {
        dispatch_async(dispatch_get_main_queue(), ^{
            callback([json UTF8String]);
        });
    }
}

- (void)authorizationController:(ASAuthorizationController *)controller
            didCompleteWithError:(NSError *)error {
    _controller = nil;
    UnityPause(false);

    NSDictionary *result = @{ @"success" : @NO, @"errorCode" : [self errorCodeFor:error] };
    NSData *jsonData = [NSJSONSerialization dataWithJSONObject:result options:0 error:nil];
    NSString *json = [[NSString alloc] initWithData:jsonData encoding:NSUTF8StringEncoding];

    void (*callback)(const char *) = _signInCallback;
    _signInCallback = NULL;
    if (callback != NULL) {
        dispatch_async(dispatch_get_main_queue(), ^{
            callback([json UTF8String]);
        });
    }
}

@end

// ─── C bridge for Unity DllImport("__Internal") ──────────────────────────────

extern "C" {

void _spiro_apple_sign_in(void (*callback)(const char *)) {
    [[SpiroAppleSignIn shared] signInWithCallback:callback];
}

} // extern "C"
