package com.pocketdesk.app;

import android.app.Application;

public class App extends Application {
    @Override public void onCreate() { super.onCreate(); Store.init(this); }
}
