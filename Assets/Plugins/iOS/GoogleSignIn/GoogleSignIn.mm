/**
 * Copyright 2017 Google Inc.
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */
#import "GoogleSignIn.h"
#import <GoogleSignIn/GIDConfiguration.h>
#import <GoogleSignIn/GIDGoogleUser.h>
#import <GoogleSignIn/GIDProfileData.h>
#import <GoogleSignIn/GIDSignIn.h>
#import <GoogleSignIn/GIDSignInResult.h>
#import <GoogleSignIn/GIDToken.h>

#import <memory>

static const int kStatusCodeSuccessCached = -1;
static const int kStatusCodeSuccess = 0;
static const int kStatusCodeApiNotConnected = 1;
static const int kStatusCodeCanceled = 2;
static const int kStatusCodeInterrupted = 3;
static const int kStatusCodeInvalidAccount = 4;
static const int kStatusCodeTimeout = 5;
static const int kStatusCodeDeveloperError = 6;
static const int kStatusCodeInternalError = 7;
static const int kStatusCodeNetworkError = 8;
static const int kStatusCodeError = 9;

void UnpauseUnityPlayer() {
  dispatch_async(dispatch_get_main_queue(), ^{
    if (UnityIsPaused() > 0) {
      UnityPause(0);
    }
  });
}

struct SignInResult {
  int result_code;
  bool finished;
};

std::unique_ptr<SignInResult> currentResult_;
NSRecursiveLock *resultLock = [NSRecursiveLock alloc];

// Server auth code from the most recent interactive sign-in.
// GIDSignInResult (not GIDGoogleUser) owns serverAuthCode in SDK v6+.
static NSString *lastServerAuthCode_ = nil;

// Scopes and hint stored from Configure() for use when SignIn() is called.
static NSMutableArray *pendingScopes_ = nil;
static NSString *pendingHint_ = nil;

@implementation GoogleSignInHandler
// SDK v6+: no delegate protocol — results come back via completion blocks.
@end

extern "C" {

void *GoogleSignIn_Create(void *data) { return NULL; }

void GoogleSignIn_EnableDebugLogging(void *unused, bool flag) {
  if (flag) {
    NSLog(@"GoogleSignIn: No optional logging available on iOS");
  }
}

bool GoogleSignIn_Configure(void *unused, bool useGameSignIn,
                            const char *webClientId, bool requestAuthCode,
                            bool forceTokenRefresh, bool requestEmail,
                            bool requestIdToken, bool hidePopups,
                            const char **additionalScopes, int scopeCount,
                            const char *accountName) {
  // Read CLIENT_ID from the embedded GoogleService-Info.plist.
  NSString *clientID = nil;
  NSString *path = [[NSBundle mainBundle] pathForResource:@"GoogleService-Info"
                                                   ofType:@"plist"];
  if (path) {
    NSDictionary *dict = [NSDictionary dictionaryWithContentsOfFile:path];
    clientID = dict[@"CLIENT_ID"];
  }

  NSString *serverClientID =
      webClientId ? [NSString stringWithUTF8String:webClientId] : nil;

  GIDConfiguration *config =
      [[GIDConfiguration alloc] initWithClientID:clientID
                                  serverClientID:serverClientID];
  [GIDSignIn sharedInstance].configuration = config;

  pendingScopes_ = nil;
  if (scopeCount > 0) {
    pendingScopes_ = [[NSMutableArray alloc] initWithCapacity:scopeCount];
    for (int i = 0; i < scopeCount; i++) {
      [pendingScopes_ addObject:[NSString stringWithUTF8String:additionalScopes[i]]];
    }
  }

  pendingHint_ = accountName ? [NSString stringWithUTF8String:accountName] : nil;

  return !useGameSignIn;
}

static SignInResult *startSignIn() {
  bool busy = false;
  [resultLock lock];
  if (!currentResult_ || currentResult_->finished) {
    currentResult_.reset(new SignInResult());
    currentResult_->result_code = 0;
    currentResult_->finished = false;
  } else {
    busy = true;
  }
  [resultLock unlock];

  if (busy) {
    NSLog(@"ERROR: There is already a pending sign-in operation.");
    return new SignInResult{.result_code = kStatusCodeDeveloperError,
                            .finished = true};
  }
  return nullptr;
}

static void ApplySignInError(NSError *error) {
  if (!currentResult_) return;
  if (!error) {
    currentResult_->result_code = kStatusCodeError;
  } else {
    switch (error.code) {
    case kGIDSignInErrorCodeUnknown:
      currentResult_->result_code = kStatusCodeError;
      break;
    case kGIDSignInErrorCodeKeychain:
      currentResult_->result_code = kStatusCodeInternalError;
      break;
    case kGIDSignInErrorCodeHasNoAuthInKeychain:
      currentResult_->result_code = kStatusCodeError;
      break;
    case kGIDSignInErrorCodeCanceled:
      currentResult_->result_code = kStatusCodeCanceled;
      break;
    default:
      NSLog(@"Unmapped error code: %ld, returning Error",
            static_cast<long>(error.code));
      currentResult_->result_code = kStatusCodeError;
    }
  }
  currentResult_->finished = true;
}

void *GoogleSignIn_SignIn() {
  SignInResult *result = startSignIn();
  if (!result) {
    UnityPause(true);
    [[GIDSignIn sharedInstance]
        signInWithPresentingViewController:UnityGetGLViewController()
                                      hint:pendingHint_
                          additionalScopes:pendingScopes_
                                completion:^(GIDSignInResult *signInResult,
                                             NSError *error) {
          UnityPause(false);
          [resultLock lock];
          if (error == nil && signInResult != nil) {
            NSLog(@"GoogleSignIn_SignIn: SUCCESS");
            lastServerAuthCode_ = signInResult.serverAuthCode;
            if (currentResult_) {
              currentResult_->result_code = kStatusCodeSuccess;
              currentResult_->finished = true;
            }
          } else {
            NSLog(@"GoogleSignIn_SignIn: %@",
                  error ? error.localizedDescription : @"nil result");
            ApplySignInError(error);
          }
          [resultLock unlock];
        }];
    result = currentResult_.get();
  }
  return result;
}

void *GoogleSignIn_SignInSilently() {
  SignInResult *result = startSignIn();
  if (!result) {
    [[GIDSignIn sharedInstance]
        restorePreviousSignInWithCompletion:^(GIDGoogleUser *user,
                                              NSError *error) {
          [resultLock lock];
          if (error == nil && user != nil) {
            NSLog(@"GoogleSignIn_SignInSilently: SUCCESS");
            if (currentResult_) {
              currentResult_->result_code = kStatusCodeSuccess;
              currentResult_->finished = true;
            }
          } else {
            NSLog(@"GoogleSignIn_SignInSilently: %@",
                  error ? error.localizedDescription : @"nil user");
            ApplySignInError(error);
          }
          [resultLock unlock];
          UnpauseUnityPlayer();
        }];
    result = currentResult_.get();
  }
  return result;
}

void GoogleSignIn_Signout() {
  [[GIDSignIn sharedInstance] signOut];
}

void GoogleSignIn_Disconnect() {
  [[GIDSignIn sharedInstance] disconnectWithCompletion:nil];
}

bool GoogleSignIn_Pending(SignInResult *result) {
  volatile bool ret;
  [resultLock lock];
  ret = !result->finished;
  [resultLock unlock];
  return ret;
}

GIDGoogleUser *GoogleSignIn_Result(SignInResult *result) {
  if (result && result->finished) {
    return [GIDSignIn sharedInstance].currentUser;
  }
  return nullptr;
}

int GoogleSignIn_Status(SignInResult *result) {
  if (result) {
    return result->result_code;
  }
  return kStatusCodeDeveloperError;
}

void GoogleSignIn_DisposeFuture(SignInResult *result) {
  if (result == currentResult_.get()) {
    currentResult_.reset(nullptr);
  } else {
    delete result;
  }
}

static size_t CopyNSString(NSString *src, char *dest, size_t len) {
  if (dest && src && len) {
    const char *string = [src UTF8String];
    strncpy(dest, string, len);
    return len;
  }
  return src ? src.length + 1 : 0;
}

// serverAuthCode lives on GIDSignInResult in SDK v6+, captured at sign-in time.
size_t GoogleSignIn_GetServerAuthCode(GIDGoogleUser *guser, char *buf,
                                      size_t len) {
  return CopyNSString(lastServerAuthCode_, buf, len);
}

size_t GoogleSignIn_GetDisplayName(GIDGoogleUser *guser, char *buf,
                                   size_t len) {
  return CopyNSString(guser.profile.name, buf, len);
}

size_t GoogleSignIn_GetEmail(GIDGoogleUser *guser, char *buf, size_t len) {
  return CopyNSString(guser.profile.email, buf, len);
}

size_t GoogleSignIn_GetFamilyName(GIDGoogleUser *guser, char *buf, size_t len) {
  return CopyNSString(guser.profile.familyName, buf, len);
}

size_t GoogleSignIn_GetGivenName(GIDGoogleUser *guser, char *buf, size_t len) {
  return CopyNSString(guser.profile.givenName, buf, len);
}

// idToken is now a GIDToken object in SDK v6+; use .tokenString.
size_t GoogleSignIn_GetIdToken(GIDGoogleUser *guser, char *buf, size_t len) {
  return CopyNSString(guser.idToken.tokenString, buf, len);
}

size_t GoogleSignIn_GetImageUrl(GIDGoogleUser *guser, char *buf, size_t len) {
  NSURL *url = [guser.profile imageURLWithDimension:128];
  NSString *val = url ? [url absoluteString] : nullptr;
  return CopyNSString(val, buf, len);
}

size_t GoogleSignIn_GetUserId(GIDGoogleUser *guser, char *buf, size_t len) {
  return CopyNSString(guser.userID, buf, len);
}

} // extern "C"
